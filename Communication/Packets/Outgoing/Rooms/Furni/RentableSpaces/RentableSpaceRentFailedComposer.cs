using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Rooms.RentableSpaces;

namespace Plus.Communication.Packets.Outgoing.Rooms.Furni.RentableSpaces;

public sealed class RentableSpaceRentFailedComposer(RentableSpaceError reason) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.RentableSpaceRentFailedComposer;

    public void Compose(IOutgoingPacket packet) => packet.WriteInteger((int)reason);
}
