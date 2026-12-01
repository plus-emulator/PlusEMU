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
    public FrameConnection(Stream input, Stream output, int largestIncomingFrame, string name) => throw new NotImplementedException();

    public bool IsOpen => throw new NotImplementedException();

    public void Start(IFrameHandler handler) => throw new NotImplementedException();

    /// <summary>Returns false when the connection is closed.</summary>
    public bool Send<T>(in T message) where T : IWireMessage<T> => throw new NotImplementedException();

    public void Dispose() => throw new NotImplementedException();
}
