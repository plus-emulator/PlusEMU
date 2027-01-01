using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Outgoing.Newcomers;

/// <summary>Answers the choice of a first room. The room id is 0 when there is no room, and the client then goes to the hotel view.</summary>
public sealed class SelectInitialRoomComposer(uint roomId) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.SelectInitialRoomComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteShort((short)(roomId == 0 ? 1 : 0));
        packet.WriteUInteger(roomId);
    }
}
