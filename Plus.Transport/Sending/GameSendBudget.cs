namespace Plus.Communication.Abstractions;

internal sealed class GameSendBudget
{
    internal const int SmallQueueBytes = 256 * 1024;
    private const int PacketLimit = 512 * 1024;
    private readonly Lock _gate = new();
    private readonly int _byteLimit;
    private readonly int _reserve;
    private int _pendingBytes;
    private int _pendingPackets;

    internal GameSendBudget() : this(256 * 1024 * 1024, 32 * 1024 * 1024) { }

    internal GameSendBudget(int byteLimit, int reserve = 0)
    {
        _byteLimit = byteLimit;
        _reserve = reserve;
    }

    internal bool TryReserve(int bytes, int clientBytes = 0, int clientPackets = 0)
    {
        // A slow reader must leave room for small queues, including their packet slots.
        var small = clientBytes + bytes <= SmallQueueBytes && clientPackets < 256;
        var byteLimit = small ? _byteLimit : _byteLimit - _reserve;
        var packetLimit = small ? PacketLimit : PacketLimit * 7 / 8;

        lock (_gate) {
            if (_pendingPackets >= packetLimit || bytes > byteLimit - _pendingBytes) {
                return false;
            }

            _pendingBytes += bytes;
            _pendingPackets++;

            return true;
        }
    }

    internal void Release(int bytes, int packets = 1)
    {
        lock (_gate) {
            _pendingBytes -= bytes;
            _pendingPackets -= packets;
        }
    }
}
