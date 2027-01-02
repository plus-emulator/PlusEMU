using Plus.Communication.Packets.Outgoing.Marketplace;
using Plus.HabboHotel.Catalog.Marketplace;
using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Incoming.Marketplace;

internal class CancelAllOffersEvent(IMarketplaceManager marketplace) : IPacketEvent
{
    public async Task Parse(GameClient session, IIncomingPacket packet)
    {
        var returned = await marketplace.TryCancelAllOffers(session.GetHabbo());
        session.Send(new MarketplaceCancelAllOffersResultComposer(returned, returned.Count > 0));
    }
}
