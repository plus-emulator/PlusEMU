using System.Buffers.Binary;
using System.Collections.Concurrent;

namespace Plus.Plugin.Protocol;

internal interface IFrameHandler
{
    /// <summary>Runs on the reader thread. The body is only valid during the call.</summary>
    void OnFrame(MessageKind kind, ReadOnlySpan<byte> body);

    /// <summary>Runs once, when the connection has ended for any reason.</summary>
    void OnClosed(Exception? error);
}

/// <summary>Sends and receives whole messages over a pair of byte streams.</summary>
internal sealed class FrameConnection : IDisposable
{
    private const int HeaderSize = 5;

    [ThreadStatic]
    private static WireWriter? _writer;

    private readonly Stream _input;
    private readonly Stream _output;
    private readonly int _largestIncomingFrame;
    private readonly string _name;
    private readonly Lock _sendLock = new();
    private readonly BlockingCollection<(byte[] Frame, int Charge)>? _sendQueue;
    private readonly int _sendQueueBytes;
    private IFrameHandler? _handler;
    private int _waitingBytes;
    private int _closed;
    private int _refusing;
    private Exception? _refused;
    private int _outputClosed;
    private readonly object _stateGate = new();
    private ulong _stateSent;
    private ulong _stateTaken;
    private bool _readEnded;

    /// <param name="sendQueueBytes">
    /// With a value above 0, a send only queues the message and a writer thread sends it. A send then never waits
    /// for the other side. The connection closes when more bytes than this wait to be sent.
    /// </param>
    public FrameConnection(Stream input, Stream output, int largestIncomingFrame, string name, int sendQueueBytes = 0)
    {
        _input = input;
        _output = output;
        _largestIncomingFrame = largestIncomingFrame;
        _name = name;
        _sendQueueBytes = sendQueueBytes;
        _sendQueue = sendQueueBytes > 0 ? new() : null;
    }

    public bool IsOpen => Volatile.Read(ref _closed) == 0 && Volatile.Read(ref _refusing) == 0;

    /// <summary>The bytes waiting to be delivered, including referenced payloads.</summary>
    public int WaitingBytes => Volatile.Read(ref _waitingBytes);

    /// <summary>How many messages with rights or rows of players were sent.</summary>
    public ulong StateSent => Volatile.Read(ref _stateSent);

    /// <summary>Waits until that many messages with rights or rows of players are taken in. Returns false when the connection ends first.</summary>
    public bool WaitForState(ulong count)
    {
        if (Volatile.Read(ref _stateTaken) >= count) {
            return true;
        }

        lock (_stateGate) {
            while (_stateTaken < count) {
                if (_readEnded) {
                    return false;
                }

                Monitor.Wait(_stateGate);
            }
        }

        return true;
    }

    /// <summary>The plugin process takes these in on the thread that reads, so they are there before the next message is read.</summary>
    private static bool IsState(MessageKind kind) => kind is MessageKind.PlayerRights or MessageKind.PlayerData;

    public void Start(IFrameHandler handler)
    {
        _handler = handler;
        new Thread(ReadLoop) { IsBackground = true, Name = $"plugin-channel-{_name}" }.Start();

        if (_sendQueue != null) {
            new Thread(WriteLoop) { IsBackground = true, Name = $"plugin-channel-{_name}-send" }.Start();
        }
    }

    /// <summary>Returns false when the connection is closed.</summary>
    public bool Send<T>(in T message) where T : IWireMessage<T> => Send(message, 0);

    internal bool Send<T>(in T message, int referencedBytes) where T : IWireMessage<T>
    {
        if (!IsOpen) {
            return false;
        }

        ArgumentOutOfRangeException.ThrowIfNegative(referencedBytes);
        var writer = _writer ??= new(1024);
        writer.Reset();
        var header = writer.Skip(HeaderSize);
        message.Write(writer);
        writer.PatchInt32(header, writer.Length - HeaderSize);
        writer.PatchByte(header + 4, (byte)T.Wire);

        var sent = _sendQueue == null ? Write(writer.Written) : Queue(writer.Written.ToArray(), checked(writer.Length + referencedBytes));

        if (sent && IsState(T.Wire)) {
            Interlocked.Increment(ref _stateSent);
        }

        return sent;
    }

    private bool Write(ReadOnlySpan<byte> frame)
    {
        try {
            lock (_sendLock) {
                _output.Write(frame);
                _output.Flush();

                // A close that came during the write left the output to this thread.
                if (!IsOpen) {
                    CloseOutput();
                }
            }

            return true;
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException) {
            Close(null);

            return false;
        }
    }

    private void CloseOutput()
    {
        if (Interlocked.Exchange(ref _outputClosed, 1) != 0) {
            return;
        }

        try {
            _output.Dispose();
        }
        catch (IOException) {
        }
    }

    private bool TryCharge(int bytes)
    {
        var current = WaitingBytes;

        while (bytes <= _sendQueueBytes - current) {
            var previous = Interlocked.CompareExchange(ref _waitingBytes, current + bytes, current);

            if (previous == current) {
                return true;
            }

            current = previous;
        }

        return false;
    }

    private bool Queue(byte[] frame, int charge)
    {
        if (!TryCharge(charge)) {
            // The sender may hold locks of its own, and the close handler takes other locks. So the close runs on another thread.
            // Another thread may close first, for example the one that writes. It then closes with this reason.
            var error = new IOException($"More than {_sendQueueBytes} bytes wait to be sent. The other side does not read.");
            Interlocked.CompareExchange(ref _refused, error, null);
            Volatile.Write(ref _refusing, 1);
            ThreadPool.UnsafeQueueUserWorkItem(_ => Close(error), null);

            return false;
        }

        try {
            _sendQueue!.Add((frame, charge));

            return true;
        }
        catch (InvalidOperationException) {
            Interlocked.Add(ref _waitingBytes, -charge);

            return false;
        }
    }

    private void WriteLoop()
    {
        try {
            DrainQueue();
        }
        finally {
            lock (_sendLock) {
                CloseOutput();
            }
        }
    }

    private void DrainQueue()
    {
        const int capacity = 16 * 1024;
        byte[]? batch = null;

        foreach (var (frame, initialCharge) in _sendQueue!.GetConsumingEnumerable()) {
            var charge = initialCharge;
            ReadOnlySpan<byte> pending = frame;

            // Combine frames already waiting. Never hold the last frame for a later send.
            while (pending.Length < capacity && _sendQueue.TryTake(out var next)) {
                if (next.Frame.Length > capacity - pending.Length) {
                    if (!WriteQueued(pending, charge)) {
                        return;
                    }

                    pending = next.Frame;
                    charge = next.Charge;
                    break;
                }

                batch ??= new byte[capacity];

                if (pending.Length == frame.Length) {
                    pending.CopyTo(batch);
                }

                next.Frame.CopyTo(batch, pending.Length);
                charge += next.Charge;
                pending = batch.AsSpan(0, pending.Length + next.Frame.Length);
            }

            if (!WriteQueued(pending, charge)) {
                break;
            }
        }
    }

    private bool WriteQueued(ReadOnlySpan<byte> frames, int charge)
    {
        if (!Write(frames)) {
            return false;
        }

        Interlocked.Add(ref _waitingBytes, -charge);

        return true;
    }

    public void Dispose() => Close(null);

    private void ReadLoop()
    {
        var header = new byte[HeaderSize];
        var body = new byte[4096];
        Exception? error = null;

        try {
            while (IsOpen) {
                if (!ReadWhole(header, HeaderSize, endAllowed: true)) {
                    break;
                }

                var length = BinaryPrimitives.ReadInt32LittleEndian(header);

                if (length < 0 || length > _largestIncomingFrame) {
                    throw new WireFormatException($"A message of {length} bytes is above the limit of {_largestIncomingFrame} bytes.");
                }

                if (length > body.Length) {
                    body = new byte[Math.Min(_largestIncomingFrame, Math.Max(length, body.Length * 2))];
                }

                ReadWhole(body, length, endAllowed: false);
                var kind = (MessageKind)header[4];
                _handler!.OnFrame(kind, body.AsSpan(0, length));

                if (IsState(kind)) {
                    lock (_stateGate) {
                        _stateTaken++;
                        Monitor.PulseAll(_stateGate);
                    }
                }
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException) {
            error = IsOpen ? e : null;
        }
        catch (Exception e) {
            error = e;
        }

        lock (_stateGate) {
            _readEnded = true;
            Monitor.PulseAll(_stateGate);
        }

        Close(error);

        try {
            _input.Dispose();
        }
        catch (IOException) {
        }
    }

    private bool ReadWhole(byte[] buffer, int count, bool endAllowed)
    {
        var read = 0;

        while (read < count) {
            var n = _input.Read(buffer, read, count - read);

            if (n == 0) {
                if (endAllowed && read == 0) {
                    return false;
                }

                throw new WireFormatException("The other side closed the connection in the middle of a message.");
            }

            read += n;
        }

        return true;
    }

    private void Close(Exception? error)
    {
        if (Interlocked.Exchange(ref _closed, 1) != 0) {
            return;
        }

        error ??= Volatile.Read(ref _refused);

        // Closing a pipe waits for a read or write that is in progress on it, so a close never closes a stream that
        // another thread uses right now. The reader thread closes the input. The output is closed here when no
        // write runs, or else by the thread that writes. Closing the output makes the other side end.
        if (_sendQueue != null && _handler != null) {
            _sendQueue.CompleteAdding();
        }
        else if (_sendLock.TryEnter()) {
            try {
                CloseOutput();
            }
            finally {
                _sendLock.Exit();
            }
        }

        if (_handler == null) {
            _input.Dispose();
        }

        _handler?.OnClosed(error);
    }
}
