namespace Plus.Communication.Abstractions;

internal sealed class GameSendBudget
{
    internal const int SmallQueueBytes = 256 * 1024;
    private const int PacketLimit = 512 * 1024;
    private readonly int _byteLimit;
    private readonly int _reserve;
    // Change the byte and packet counts together. Neither may pass its limit while another writer reserves space.
    private long _pending;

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

        var current = Volatile.Read(ref _pending);

        while (true) {
            var pendingBytes = unchecked((int)current);
            var pendingPackets = (int)(current >> 32);

            if (pendingPackets >= packetLimit || bytes > byteLimit - pendingBytes) {
                return false;
            }

            var previous = Interlocked.CompareExchange(ref _pending, current + Counts(bytes, 1), current);

            if (previous == current) {
                return true;
            }

            current = previous;
        }
    }

    internal void Release(int bytes, int packets = 1) => Interlocked.Add(ref _pending, -Counts(bytes, packets));

    private static long Counts(int bytes, int packets) => ((long)packets << 32) + bytes;
}
