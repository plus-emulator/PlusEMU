using Plus.HabboHotel.Catalog.TargetedOffers;
using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Incoming.Catalog;

public sealed class GetTargetedOfferEvent(ITargetedOfferService offers) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        offers.Send(session, packet.ReadInt());

        return Task.CompletedTask;
    }
}
