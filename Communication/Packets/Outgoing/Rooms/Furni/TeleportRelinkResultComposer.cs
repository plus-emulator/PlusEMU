using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Outgoing.Rooms.Furni;

public sealed class TeleportRelinkResultComposer(bool success) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.TeleportRelinkResultComposer;

    public void Compose(IOutgoingPacket packet) => packet.WriteShort((short)(success ? 0 : 1));
}
