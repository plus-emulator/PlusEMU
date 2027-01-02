using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Rooms.RentableSpaces;

namespace Plus.Communication.Packets.Outgoing.Rooms.Furni.RentableSpaces;

public sealed class RentableSpaceComposer(RentableSpaceStatus status) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.RentableSpaceComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteBoolean(status.IsRented);
        packet.WriteInteger((int)status.CanRent);
        packet.WriteInteger(status.RenterId);
        packet.WriteString(status.RenterName);
        packet.WriteInteger(status.SecondsLeft);
        packet.WriteInteger(status.Price);
        // The Volt client reads the kind of the price here. Other clients stop before it and show credits.
        packet.WriteInteger(status.PointsType);
    }
}
