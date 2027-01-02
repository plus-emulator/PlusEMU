using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Outgoing.Rooms.Queue;

public sealed class YouAreNotSpectatorComposer(uint roomId) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.YouAreNotSpectatorComposer;

    public void Compose(IOutgoingPacket packet) => packet.WriteUInteger(roomId);
}
