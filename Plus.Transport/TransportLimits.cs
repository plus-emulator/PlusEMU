namespace Plus.Communication.Abstractions;

internal static class TransportLimits
{
    internal static readonly TimeSpan DrainTimeout = TimeSpan.FromSeconds(2);

    /// <summary>
    /// The most received data a connection may have waiting for the packet handler, and the most its transport may
    /// buffer: room for four of the largest game packets.
    /// </summary>
    internal const int ReceiveBufferLimit = 2 * 1024 * 1024;

    /// <summary>
    /// A received chunk that waits for the handler also holds its copy and async state, just under 512 bytes, so it
    /// counts this much against <see cref="ReceiveBufferLimit"/> on top of its data.
    /// </summary>
    internal const int WaitingChunkOverhead = 512;
    internal const int MaxReceiveChunk = ReceiveBufferLimit - WaitingChunkOverhead;

    /// <summary>The most a connection may have waiting to be sent. A client that leaves more unread is not reading.</summary>
    internal const int SendBufferLimit = 8 * 1024 * 1024;

    /// <summary>The most packets a connection may send in one burst. It earns back <see cref="PacketsPerSecond"/> each second.</summary>
    internal const int PacketBurstLimit = 500;

    internal const int PacketsPerSecond = 50;
}
