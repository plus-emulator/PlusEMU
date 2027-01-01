using System.Buffers.Binary;
using System.Diagnostics;
using System.Net.Sockets;

namespace Plus.Plugin.Protocol;

internal enum LineRead
{
    Message,

    /// <summary>The deadline passed before the whole message came.</summary>
    NotYet,
    Gone,
}

/// <summary>One socket that carries whole messages. One thread uses it at a time.</summary>
internal sealed class HookLine : IDisposable
{
    private const int HeaderSize = 5;

    private readonly Socket _socket;
    private readonly int _largestFrame;
    private readonly WireWriter _writer = new(1024);
    private byte[] _frame = new byte[HeaderSize + 4096];

    // How many bytes of the frame are read, and how many of them belong to the message that the last read gave out.
    private int _have;
    private int _given;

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

    /// <summary>Reads one message and waits for it without a limit. Returns false when the other side is gone. The body is valid until the next read.</summary>
    public bool TryRead(out MessageKind kind, out ReadOnlySpan<byte> body) => Read(0, forever: true, out kind, out body) == LineRead.Message;

    /// <summary>
    /// Reads one message and waits for its bytes until the deadline. A message that is not whole by then stays on the line,
    /// and the next read goes on with it. The body is valid until the next read.
    /// </summary>
    public LineRead Read(long deadline, bool forever, out MessageKind kind, out ReadOnlySpan<byte> body)
    {
        kind = default;
        body = default;

        if (_given != 0) {
            _have -= _given;
            Buffer.BlockCopy(_frame, _given, _frame, 0, _have);
            _given = 0;
        }

        try {
            while (true) {
                if (_have >= HeaderSize) {
                    var length = BinaryPrimitives.ReadInt32LittleEndian(_frame);
                    MakeRoom(length);

                    if (_have >= HeaderSize + length) {
                        kind = (MessageKind)_frame[4];
                        body = _frame.AsSpan(HeaderSize, length);
                        _given = HeaderSize + length;

                        return LineRead.Message;
                    }
                }

                if (!forever && !ReadableBefore(deadline)) {
                    return LineRead.NotYet;
                }

                // One read takes the header and the body together when both are there.
                var read = _socket.Receive(_frame, _have, _frame.Length - _have, SocketFlags.None);

                if (read == 0) {
                    return LineRead.Gone;
                }

                _have += read;
            }
        }
        catch (Exception e) when (e is SocketException or ObjectDisposedException) {
            return LineRead.Gone;
        }
    }

    private void MakeRoom(int length)
    {
        if (length < 0 || length > _largestFrame) {
            throw new WireFormatException($"A message of {length} bytes is above the limit of {_largestFrame} bytes.");
        }

        if (length > _frame.Length - HeaderSize) {
            Array.Resize(ref _frame, HeaderSize + Math.Min(_largestFrame, Math.Max(length, _frame.Length * 2)));
        }
    }

    private bool ReadableBefore(long deadline)
    {
        while (true) {
            var remaining = deadline - Stopwatch.GetTimestamp();

            if (remaining <= 0) {
                return Readable(0);
            }

            // A timed wait counts whole milliseconds, on Windows in steps of about 15 milliseconds. The rest is spent in a loop.
            // No whole millisecond is held back for the loop, because a thread in the loop takes a core from the plugin process.
            var blocking = Math.Min(remaining * 1000 / Stopwatch.Frequency, 1_000_000) - (OperatingSystem.IsWindows() ? 15 : 0);

            if (blocking > 0) {
                if (Readable((int)blocking * 1000)) {
                    return true;
                }

                continue;
            }

            var spin = new SpinWait();

            while (Stopwatch.GetTimestamp() < deadline) {
                if (Readable(0)) {
                    return true;
                }

                spin.SpinOnce(sleep1Threshold: -1);
            }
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
    /// <summary>How many bytes the plugin process writes first on each line, to show that the line is its own.</summary>
    public const int TokenBytes = 16;

    private const int Most = 4;

    // Lines of others may wait next to those of the plugin process. They are closed, and must not keep its lines out.
    private const int Waiting = 16;

    // A process that hangs must not hold a game thread in a write. A read only starts when bytes wait, so its limit is never reached.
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

    /// <summary>Like <see cref="Listen"/>, but returns null when this computer cannot open lines.</summary>
    public static HookLines? TryListen(string? under = null)
    {
        try {
            return Listen(under);
        }
        catch (Exception e) when (e is SocketException or IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException) {
            return null;
        }
    }

    /// <param name="under">The folder for the place where the lines connect. The folder for temporary files when null.</param>
    public static HookLines Listen(string? under = null)
    {
        // The folder is only open to the user of the emulator, so no other user can connect.
        var folder = under == null ? Directory.CreateTempSubdirectory("plus-hooks-").FullName : OwnFolder(under);
        var path = System.IO.Path.Combine(folder, "s");
        Socket? listener = null;

        try {
            listener = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            listener.Bind(new UnixDomainSocketEndPoint(path));
            listener.Listen(Waiting);

            return new(listener, path);
        }
        catch {
            listener?.Dispose();
            Remove(path);

            throw;
        }
    }

    private static string OwnFolder(string under)
    {
        var folder = System.IO.Path.Combine(under, "plus-hooks-" + System.IO.Path.GetRandomFileName());

        return OperatingSystem.IsWindows()
            ? Directory.CreateDirectory(folder).FullName
            : Directory.CreateDirectory(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute).FullName;
    }

    /// <summary>Takes the lines that the plugin process has connected so far. After this no more lines are taken.</summary>
    public void AcceptWaiting(int largestFrame, ReadOnlySpan<byte> token)
    {
        lock (_lifecycle) {
            if (_listener == null || _disposed) {
                return;
            }

            var lines = new List<HookLine>();
            _listener.Blocking = false;

            try {
                for (var taken = 0; taken < Waiting; taken++) {
                    var socket = _listener.Accept();

                    if (lines.Count < Most && HasToken(socket, token)) {
                        socket.Blocking = true;
                        socket.SendTimeout = StallMilliseconds;
                        socket.ReceiveTimeout = StallMilliseconds;
                        lines.Add(new(socket, largestFrame));
                    }
                    else {
                        socket.Dispose();
                    }
                }
            }
            catch (SocketException) {
                // No more lines wait.
            }

            StopListening();
            Volatile.Write(ref _lines, lines.ToArray());
        }
    }

    /// <summary>The plugin process wrote its token before it said that its lines are ready, so a line of its own has the token waiting.</summary>
    private static bool HasToken(Socket socket, ReadOnlySpan<byte> token)
    {
        Span<byte> sent = stackalloc byte[TokenBytes];

        try {
            if (token.Length != TokenBytes || socket.Available < TokenBytes || socket.Receive(sent) != TokenBytes) {
                return false;
            }

            // Every byte is compared, so the time does not tell how many bytes were right.
            var differing = 0;

            for (var i = 0; i < TokenBytes; i++) {
                differing |= sent[i] ^ token[i];
            }

            return differing == 0;
        }
        catch (SocketException) {
            return false;
        }
    }

    /// <summary>
    /// Asks on a free line and waits for the answer until the limit has passed since <paramref name="started"/>.
    /// Returns false when no line is free. The caller then asks another way.
    /// </summary>
    /// <param name="fault">What the plugin process sent that broke the format, or null.</param>
    public bool TryAsk(ushort plugin, ushort type, ushort handler, byte[] body, ulong after, long started, TimeSpan limit, out WaitOutcome outcome, out Reply reply, out long elapsed, out string? fault)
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

                if (!line.Send(new Hook(number, plugin, type, handler, body) { After = after })) {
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

    /// <summary>Reads the answer that came too late for its question, as far as it is there. Returns false when it has not all come yet.</summary>
    private static bool ReadLate(HookLine line, ref string? fault)
    {
        if (Read(line, Stopwatch.GetTimestamp(), false, line.Late, out _, ref fault) != LineRead.Message) {
            return false;
        }

        line.Late = 0;

        return true;
    }

    private static WaitOutcome Wait(HookLine line, uint number, long started, TimeSpan limit, out Reply reply, out long elapsed, ref string? fault)
    {
        reply = default;
        var forever = limit == Timeout.InfiniteTimeSpan;
        var duration = forever ? 0 : (long)(limit.TotalSeconds * Stopwatch.Frequency);

        switch (Read(line, started + duration, forever, number, out var result, ref fault)) {
            case LineRead.Message:
                reply = new((byte)result.Status, "", result.Body);
                elapsed = Math.Max(0, Stopwatch.GetTimestamp() - started);

                return WaitOutcome.Answered;
            case LineRead.NotYet:
                line.Late = number;
                elapsed = duration;

                return WaitOutcome.TimedOut;
            default:
                elapsed = Math.Max(0, Stopwatch.GetTimestamp() - started);

                return WaitOutcome.Closed;
        }
    }

    /// <summary>Reads the answer with this number. Any other message breaks the line, because a line carries one question at a time.</summary>
    private static LineRead Read(HookLine line, long deadline, bool forever, uint number, out HookResult result, ref string? fault)
    {
        result = default;

        try {
            var read = line.Read(deadline, forever, out var kind, out var body);

            if (read == LineRead.NotYet) {
                return read;
            }

            if (read == LineRead.Message) {
                if (kind != MessageKind.HookResult) {
                    throw new WireFormatException($"A message of kind {(byte)kind} is not an answer to a question.");
                }

                result = WireCodec.Decode<HookResult>(body);

                if (result.Correlation != number) {
                    throw new WireFormatException($"An answer has the number {result.Correlation}, but the question on its line has the number {number}.");
                }

                return read;
            }
        }
        catch (WireFormatException e) {
            fault = e.Message;
        }

        line.Broken = true;

        return LineRead.Gone;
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
    public static Connected Connect(string path, int count, int largestFrame, Func<Hook, HookResult> answer, Action<int, Action>? run = null)
    {
        var sockets = new List<Socket>();
        // A new Guid has 122 random bits from the system, and the plugin process needs no cryptography library for it.
        var token = Guid.NewGuid().ToByteArray();

        try {
            for (var i = 0; i < count; i++) {
                var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                sockets.Add(socket);
                socket.Connect(new UnixDomainSocketEndPoint(path));

                for (var sent = 0; sent < token.Length;) {
                    sent += socket.Send(token.AsSpan(sent));
                }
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

        return new Connected(sockets, token);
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

    internal sealed class Connected(List<Socket> sockets, byte[] token) : IDisposable
    {
        /// <summary>The bytes that were written first on each line.</summary>
        public byte[] Token => token;

        public void Dispose() => sockets.ForEach(socket => socket.Dispose());
    }
}
