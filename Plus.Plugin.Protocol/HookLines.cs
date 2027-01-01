using System.Buffers.Binary;
using System.Diagnostics;
using System.Net.Sockets;

namespace Plus.Plugin.Protocol;

/// <summary>One socket that carries whole messages. One thread uses it at a time.</summary>
internal sealed class HookLine : IDisposable
{
    private const int HeaderSize = 5;

    private readonly Socket _socket;
    private readonly int _largestFrame;
    private readonly WireWriter _writer = new(1024);
    private readonly byte[] _header = new byte[HeaderSize];
    private byte[] _body = new byte[4096];

    /// <summary>1 while a thread uses the line.</summary>
    public int Busy;

    /// <summary>The number of a question whose answer did not come in time. The line is not used again until that answer is read.</summary>
    public uint Late;

    public volatile bool Broken;

    public HookLine(Socket socket, int largestFrame)
    {
        _socket = socket;
        _largestFrame = largestFrame;
    }

    /// <summary>Returns false when the other side is gone.</summary>
    public bool Send<T>(in T message) where T : IWireMessage<T>
    {
        _writer.Reset();
        var header = _writer.Skip(HeaderSize);
        message.Write(_writer);
        _writer.PatchInt32(header, _writer.Length - HeaderSize);
        _writer.PatchByte(header + 4, (byte)T.Wire);

        try {
            var frame = _writer.Written;

            while (frame.Length > 0) {
                frame = frame[_socket.Send(frame)..];
            }

            return true;
        }
        catch (Exception e) when (e is SocketException or ObjectDisposedException) {
            return false;
        }
    }

    /// <summary>True when a read would not wait. That is also so when the other side is gone.</summary>
    public bool Readable(int microseconds)
    {
        try {
            return _socket.Poll(microseconds, SelectMode.SelectRead);
        }
        catch (Exception e) when (e is SocketException or ObjectDisposedException) {
            return true;
        }
    }

    /// <summary>Reads one message. Returns false when the other side is gone. The body is valid until the next read.</summary>
    public bool TryRead(out MessageKind kind, out ReadOnlySpan<byte> body)
    {
        kind = default;
        body = default;

        if (!Fill(_header, HeaderSize)) {
            return false;
        }

        var length = BinaryPrimitives.ReadInt32LittleEndian(_header);

        if (length < 0 || length > _largestFrame) {
            throw new WireFormatException($"A message of {length} bytes is above the limit of {_largestFrame} bytes.");
        }

        if (length > _body.Length) {
            _body = new byte[Math.Min(_largestFrame, Math.Max(length, _body.Length * 2))];
        }

        if (!Fill(_body, length)) {
            return false;
        }

        kind = (MessageKind)_header[4];
        body = _body.AsSpan(0, length);

        return true;
    }

    private bool Fill(byte[] buffer, int count)
    {
        try {
            for (var read = 0; read < count;) {
                var n = _socket.Receive(buffer, read, count - read, SocketFlags.None);

                if (n == 0) {
                    return false;
                }

                read += n;
            }

            return true;
        }
        catch (Exception e) when (e is SocketException or ObjectDisposedException) {
            return false;
        }
    }

    public void Dispose() => _socket.Dispose();
}

/// <summary>
/// The lines on which the emulator asks a plugin process. The thread that asks writes the question and reads the answer itself,
/// so an answer does not wait for other threads of the emulator to run.
/// </summary>
internal sealed class HookLines : IDisposable
{
    private const int Most = 4;

    // A process that is gone or hangs must not hold a game thread in a write or in the middle of an answer.
    private const int StallMilliseconds = 1000;

    private readonly Lock _lifecycle = new();
    private Socket? _listener;
    private HookLine[] _lines = [];
    private int _lastNumber;
    private bool _disposed;

    private HookLines(Socket listener, string path)
    {
        _listener = listener;
        Path = path;
    }

    /// <summary>The place where the plugin process connects its lines.</summary>
    public string Path { get; }

    /// <summary>How many lines can carry a question.</summary>
    public int Open => Volatile.Read(ref _lines).Count(line => !line.Broken);

    public static HookLines Listen()
    {
        // The folder is only open to the user of the emulator, so no other user can connect.
        var folder = Directory.CreateTempSubdirectory("plus-hooks-").FullName;
        var path = System.IO.Path.Combine(folder, "s");
        var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);

        try {
            listener.Bind(new UnixDomainSocketEndPoint(path));
            listener.Listen(Most);

            return new(listener, path);
        }
        catch {
            listener.Dispose();
            Remove(path);

            throw;
        }
    }

    /// <summary>Takes the lines that the plugin process has connected so far. After this no more lines are taken.</summary>
    public void AcceptWaiting(int largestFrame)
    {
        lock (_lifecycle) {
            if (_listener == null || _disposed) {
                return;
            }

            var lines = new List<HookLine>();
            _listener.Blocking = false;

            try {
                while (lines.Count < Most) {
                    var socket = _listener.Accept();
                    socket.Blocking = true;
                    socket.SendTimeout = StallMilliseconds;
                    socket.ReceiveTimeout = StallMilliseconds;
                    lines.Add(new(socket, largestFrame));
                }
            }
            catch (SocketException) {
                // No more lines wait.
            }

            StopListening();
            Volatile.Write(ref _lines, lines.ToArray());
        }
    }

    /// <summary>
    /// Asks on a free line and waits for the answer until the limit has passed since <paramref name="started"/>.
    /// Returns false when no line is free. The caller then asks another way.
    /// </summary>
    /// <param name="fault">What the plugin process sent that broke the format, or null.</param>
    public bool TryAsk(ushort plugin, ushort type, ushort handler, byte[] body, long started, TimeSpan limit, out WaitOutcome outcome, out Reply reply, out long elapsed, out string? fault)
    {
        outcome = WaitOutcome.Closed;
        reply = default;
        elapsed = 0;
        fault = null;

        foreach (var line in Volatile.Read(ref _lines)) {
            if (line.Broken || Interlocked.CompareExchange(ref line.Busy, 1, 0) != 0) {
                continue;
            }

            try {
                if (line.Late != 0 && !ReadLate(line, ref fault)) {
                    continue;
                }

                var number = (uint)Interlocked.Increment(ref _lastNumber);

                if (number == 0) {
                    number = (uint)Interlocked.Increment(ref _lastNumber);
                }

                if (!line.Send(new Hook(number, plugin, type, handler, body))) {
                    line.Broken = true;

                    continue;
                }

                outcome = Wait(line, number, started, limit, out reply, out elapsed, ref fault);

                return true;
            }
            finally {
                Volatile.Write(ref line.Busy, 0);
            }
        }

        return false;
    }

    /// <summary>Reads the answer that came too late for its question. Returns false when it has not come yet.</summary>
    private static bool ReadLate(HookLine line, ref string? fault)
    {
        while (line.Late != 0 && line.Readable(0)) {
            if (!Read(line, out var result, ref fault)) {
                return false;
            }

            if (result.Correlation == line.Late) {
                line.Late = 0;
            }
        }

        return line.Late == 0;
    }

    private static WaitOutcome Wait(HookLine line, uint number, long started, TimeSpan limit, out Reply reply, out long elapsed, ref string? fault)
    {
        reply = default;
        var forever = limit == Timeout.InfiniteTimeSpan;
        var duration = forever ? 0 : (long)(limit.TotalSeconds * Stopwatch.Frequency);

        while (true) {
            if (forever ? !line.Readable(-1) : !ReadableBefore(line, started + duration)) {
                line.Late = number;
                elapsed = duration;

                return WaitOutcome.TimedOut;
            }

            if (!Read(line, out var result, ref fault)) {
                elapsed = Math.Max(0, Stopwatch.GetTimestamp() - started);

                return WaitOutcome.Closed;
            }

            if (result.Correlation != number) {
                continue;
            }

            reply = new((byte)result.Status, "", result.Body);
            elapsed = Math.Max(0, Stopwatch.GetTimestamp() - started);

            return WaitOutcome.Answered;
        }
    }

    private static bool ReadableBefore(HookLine line, long deadline)
    {
        while (true) {
            var remaining = deadline - Stopwatch.GetTimestamp();

            if (remaining <= 0) {
                return line.Readable(0);
            }

            // A timed wait counts whole milliseconds, and on Windows in steps of about 15 milliseconds. The last part is spent in a loop.
            var blocking = Math.Min(remaining * 1000 / Stopwatch.Frequency, 1_000_000) - (OperatingSystem.IsWindows() ? 15 : 0);

            if (blocking > 0) {
                if (line.Readable((int)blocking * 1000)) {
                    return true;
                }

                continue;
            }

            var spin = new SpinWait();

            while (Stopwatch.GetTimestamp() < deadline) {
                if (line.Readable(0)) {
                    return true;
                }

                spin.SpinOnce(sleep1Threshold: -1);
            }
        }
    }

    private static bool Read(HookLine line, out HookResult result, ref string? fault)
    {
        result = default;

        try {
            if (line.TryRead(out var kind, out var body)) {
                if (kind != MessageKind.HookResult) {
                    throw new WireFormatException($"A message of kind {(byte)kind} is not an answer to a question.");
                }

                result = WireCodec.Decode<HookResult>(body);

                return true;
            }
        }
        catch (WireFormatException e) {
            fault = e.Message;
        }

        line.Broken = true;

        return false;
    }

    private void StopListening()
    {
        _listener?.Dispose();
        _listener = null;
        Remove(Path);
    }

    private static void Remove(string path)
    {
        try {
            File.Delete(path);
            Directory.Delete(System.IO.Path.GetDirectoryName(path)!);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
        }
    }

    public void Dispose()
    {
        lock (_lifecycle) {
            if (_disposed) {
                return;
            }

            _disposed = true;
            StopListening();
        }

        foreach (var line in Volatile.Read(ref _lines)) {
            line.Broken = true;
            line.Dispose();
        }
    }
}

/// <summary>The side of the plugin process: each line has a thread that reads a question, answers it and writes the answer.</summary>
internal static class HookAnswerLines
{
    /// <param name="run">Runs the work of one question on the thread of a line. The first value is the number of the line.</param>
    public static IDisposable Connect(string path, int count, int largestFrame, Func<Hook, HookResult> answer, Action<int, Action>? run = null)
    {
        var sockets = new List<Socket>();

        try {
            for (var i = 0; i < count; i++) {
                var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                sockets.Add(socket);
                socket.Connect(new UnixDomainSocketEndPoint(path));
            }
        }
        catch {
            sockets.ForEach(socket => socket.Dispose());

            throw;
        }

        for (var i = 0; i < sockets.Count; i++) {
            var number = i;
            var line = new HookLine(sockets[i], largestFrame);
            new Thread(() => Answer(line, number, answer, run)) { IsBackground = true, Name = $"plugin-hook-line-{i}" }.Start();
        }

        return new Closer(sockets);
    }

    private static void Answer(HookLine line, int number, Func<Hook, HookResult> answer, Action<int, Action>? run)
    {
        try {
            while (line.TryRead(out var kind, out var body)) {
                if (kind != MessageKind.Hook) {
                    break;
                }

                var question = WireCodec.Decode<Hook>(body);
                HookResult result = default;

                if (run == null) {
                    result = answer(question);
                }
                else {
                    run(number, () => result = answer(question));
                }

                if (!line.Send(result)) {
                    break;
                }
            }
        }
        catch (WireFormatException) {
        }

        line.Dispose();
    }

    private sealed class Closer(List<Socket> sockets) : IDisposable
    {
        public void Dispose() => sockets.ForEach(socket => socket.Dispose());
    }
}
