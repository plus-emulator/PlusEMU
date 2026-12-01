using System.Buffers.Binary;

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
    private IFrameHandler? _handler;
    private int _closed;

    /// <param name="sendQueueBytes">
    /// With a value above 0, a send only queues the message and a writer thread sends it. A send then never waits
    /// for the other side. The connection closes when more bytes than this wait to be sent.
    /// </param>
    public FrameConnection(Stream input, Stream output, int largestIncomingFrame, string name, int sendQueueBytes = 0)
    {
        if (sendQueueBytes > 0) {
            throw new NotImplementedException();
        }

        _input = input;
        _output = output;
        _largestIncomingFrame = largestIncomingFrame;
        _name = name;
    }

    public bool IsOpen => Volatile.Read(ref _closed) == 0;

    public void Start(IFrameHandler handler)
    {
        _handler = handler;
        new Thread(ReadLoop) { IsBackground = true, Name = $"plugin-channel-{_name}" }.Start();
    }

    /// <summary>Returns false when the connection is closed.</summary>
    public bool Send<T>(in T message) where T : IWireMessage<T>
    {
        if (!IsOpen) {
            return false;
        }

        var writer = _writer ??= new(1024);
        writer.Reset();
        var header = writer.Skip(HeaderSize);
        message.Write(writer);
        writer.PatchInt32(header, writer.Length - HeaderSize);
        writer.PatchByte(header + 4, (byte)T.Wire);

        try {
            lock (_sendLock) {
                _output.Write(writer.Written);
                _output.Flush();
            }

            return true;
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException) {
            Close(null);

            return false;
        }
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
                _handler!.OnFrame((MessageKind)header[4], body.AsSpan(0, length));
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException) {
            error = IsOpen ? e : null;
        }
        catch (Exception e) {
            error = e;
        }

        Close(error);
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

        try {
            _output.Dispose();
        }
        catch (IOException) {
        }

        try {
            _input.Dispose();
        }
        catch (IOException) {
        }

        _handler?.OnClosed(error);
    }
}
