using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Outgoing.Rooms.Furni.Stickys;

public sealed class RequestPoleNoteComposer(uint itemId, string location) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.RequestPoleNoteComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteUInteger(itemId);
        packet.WriteString(location);
    }
}
