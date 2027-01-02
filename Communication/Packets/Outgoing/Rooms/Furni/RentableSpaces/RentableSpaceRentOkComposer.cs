using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Outgoing.Rooms.Furni.RentableSpaces;

public sealed class RentableSpaceRentOkComposer(int secondsLeft) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.RentableSpaceRentOkComposer;

    public void Compose(IOutgoingPacket packet) => packet.WriteInteger(secondsLeft);
}
