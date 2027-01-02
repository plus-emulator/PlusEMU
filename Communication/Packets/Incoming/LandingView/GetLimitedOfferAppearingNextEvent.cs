using Plus.Communication.Packets.Outgoing.Catalog;
using Plus.HabboHotel.Catalog.LimitedSales;
using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Incoming.LandingView;

internal sealed class GetLimitedOfferAppearingNextEvent(ILimitedSaleService sales) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        session.Send(new LimitedOfferAppearingNextComposer(sales.News(session.GetHabbo())));

        return Task.CompletedTask;
    }
}
