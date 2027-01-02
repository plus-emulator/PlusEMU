using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items.Rentals;

namespace Plus.Communication.Packets.Outgoing.Catalog;

public sealed class FurniRentOrBuyoutOfferComposer(FurniRentOffer offer) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.FurniRentOrBuyoutOfferComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteBoolean(offer.IsWall);
        packet.WriteString(offer.ItemName);
        packet.WriteBoolean(offer.IsBuyout);
        packet.WriteInteger(offer.Credits);
        packet.WriteInteger(offer.Points);
        packet.WriteInteger(offer.PointsType);
    }
}
