using Plus.HabboHotel.Catalog.TargetedOffers;
using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Incoming.Catalog;

public sealed class ShopTargetedOfferViewedEvent(ITargetedOfferService offers) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        var offerId = packet.ReadInt();
        offers.SaveState(session, offerId, packet.ReadInt());

        return Task.CompletedTask;
    }
}
