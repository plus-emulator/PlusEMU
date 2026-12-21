using Plus.HabboHotel.Catalog.TargetedOffers;
using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Outgoing.Catalog;

public sealed class TargetedOfferComposer(TargetedOfferSnapshot offer) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.TargetedOfferComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteInteger(offer.TrackingState);
        packet.WriteInteger(offer.Id);
        packet.WriteString(offer.Identifier);
        packet.WriteString(offer.ProductCode);
        packet.WriteInteger(offer.PriceInCredits);
        packet.WriteInteger(offer.PriceInActivityPoints);
        packet.WriteInteger(offer.ActivityPointType);
        packet.WriteInteger(offer.PurchaseLimit);
        packet.WriteInteger(offer.SecondsLeft);
        packet.WriteString(offer.Title);
        packet.WriteString(offer.Description);
        packet.WriteString(offer.ImageUrl);
        packet.WriteString(offer.IconImageUrl);
        packet.WriteInteger(offer.Type);
        packet.WriteInteger(offer.SubProductCodes.Count);

        foreach (var code in offer.SubProductCodes) {
            packet.WriteString(code);
        }
    }
}
