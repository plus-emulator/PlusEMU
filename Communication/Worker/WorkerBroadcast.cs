using System.Runtime.InteropServices;
using Plus.Plugin.Protocol;

namespace Plus.Communication.Worker;

// Only a broadcast's immutable bytes can be shared. The client ID stays on every delivery.
internal sealed class WorkerPacketWriter(FrameConnection pipe)
{
    internal const int Minimum = 1024;
    internal const int Maximum = 256 * 1024;
    private readonly Lock _gate = new();
    private ReadOnlyMemory<byte> _last;
    private uint _sequence;

    internal static uint Next(uint current) => current == uint.MaxValue ? 1u : current + 1;

    public bool Send(Guid client, ReadOnlyMemory<byte> packet)
    {
        if (packet.Length is < Minimum or > Maximum) {
            return pipe.Send(new GameMessage(Operation.Packet, client, Data: MemoryMarshal.AsMemory(packet)));
        }

        // Serialize the reference change with its place in the pipe's queue.
        lock (_gate) {
            if (_last.Equals(packet)) {
                return pipe.Send(new GameMessage(Operation.RepeatPacket, client, _sequence), referencedBytes: packet.Length);
            }

            var next = Next(_sequence);

            if (!pipe.Send(new GameMessage(Operation.SharedPacket, client, next, MemoryMarshal.AsMemory(packet)))) {
                return false;
            }

            _last = packet;
            _sequence = next;

            return true;
        }
    }
}

// One reader per worker pipe. Expand before checking the visit, since the first client may have left.
internal sealed class WorkerPacketReader
{
    private Memory<byte> _last;
    private uint _sequence;

    public GameMessage Expand(GameMessage message)
    {
        switch (message.Kind) {
            case Operation.SharedPacket:
                if (message.Number != WorkerPacketWriter.Next(_sequence)
                    || message.Data.Length is < WorkerPacketWriter.Minimum or > WorkerPacketWriter.Maximum) {
                    throw new InvalidDataException("Invalid shared packet.");
                }

                _sequence = message.Number;
                _last = message.Data;
                break;
            case Operation.RepeatPacket:
                if (_sequence == 0 || message.Number != _sequence || !message.Data.IsEmpty) {
                    throw new InvalidDataException("Unknown shared packet.");
                }

                break;
            default:
                return message;
        }

        return new(Operation.Packet, message.Client, Data: _last);
    }
}
