using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Outgoing.Rooms.Queue;

public sealed class YouAreSpectatorComposer(uint roomId) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.YouAreSpectatorComposer;

    public void Compose(IOutgoingPacket packet) => packet.WriteUInteger(roomId);
}
