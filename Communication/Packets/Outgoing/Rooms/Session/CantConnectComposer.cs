using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Rooms.Queue;

namespace Plus.Communication.Packets.Outgoing.Rooms.Session;

public class CantConnectComposer : IServerPacket
{
    private readonly RoomConnectionError _error;
    private readonly string? _reason;
    public uint MessageId => ServerPacketHeader.CantConnectComposer;
    public CantConnectComposer(RoomConnectionError error)
    {
        _error = error;
    }

    public CantConnectComposer(RoomQueueError error) : this(RoomConnectionError.Queue)
    {
        _reason = error switch
        {
            RoomQueueError.LineFull => "queue_full",
            RoomQueueError.RoomClosed => "na",
            _ => "generic"
        };
    }

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteInteger((int)_error);

        if (_reason != null) {
            packet.WriteString(_reason);
        }
    }
}
