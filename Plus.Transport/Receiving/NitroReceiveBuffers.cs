using System.Buffers;

namespace Plus.Communication.Nitro;

// Only messages that outgrow a connection's initial buffer use this budget.
internal sealed class NitroReceiveBuffers(int limit = 256 * 1024 * 1024)
{
    private readonly Lock _gate = new();
    private int _inUse;

    internal int InUse => Volatile.Read(ref _inUse);

    internal byte[]? TryRent(int minimum)
    {
        lock (_gate) {
            if (minimum > limit - _inUse) {
                return null;
            }

            var buffer = ArrayPool<byte>.Shared.Rent(minimum);

            if (buffer.Length > limit - _inUse) {
                ArrayPool<byte>.Shared.Return(buffer);

                return null;
            }

            _inUse += buffer.Length;

            return buffer;
        }
    }

    internal void Return(byte[] buffer)
    {
        ArrayPool<byte>.Shared.Return(buffer, clearArray: true);

        lock (_gate) {
            _inUse -= buffer.Length;
        }
    }
}
