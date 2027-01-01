namespace Plus.Communication.Abstractions;

internal sealed class GameReceiveBudget
{
    private long _pendingBytes;
    private double _packetAllowance = TransportLimits.PacketBurstLimit;
    private long _packetAllowanceAt;

    // Even an over-limit chunk counts until the receiver releases it in its finally block.
    internal bool AddChunk(long size) =>
        Interlocked.Add(ref _pendingBytes, size + TransportLimits.WaitingChunkOverhead) <= TransportLimits.ReceiveBufferLimit;

    internal void RemoveChunk(long size) =>
        Interlocked.Add(ref _pendingBytes, -(size + TransportLimits.WaitingChunkOverhead));

    // Runs under the receive lock, so it needs no lock of its own.
    internal bool TryTakePacket(TimeProvider clock)
    {
        var now = clock.GetTimestamp();
        var elapsed = clock.GetElapsedTime(_packetAllowanceAt, now).TotalSeconds;
        _packetAllowance = Math.Min(TransportLimits.PacketBurstLimit, _packetAllowance + elapsed * TransportLimits.PacketsPerSecond);
        _packetAllowanceAt = now;

        if (_packetAllowance < 1) {
            return false;
        }

        _packetAllowance--;

        return true;
    }
}
