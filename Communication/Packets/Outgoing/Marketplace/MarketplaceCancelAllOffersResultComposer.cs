using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Outgoing.Marketplace;

public sealed class MarketplaceCancelAllOffersResultComposer(IReadOnlyList<uint> offerIds, bool success) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.MarketplaceCancelAllOffersResultComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteInteger(offerIds.Count);

        foreach (var offerId in offerIds) {
            packet.WriteUInteger(offerId);
        }

        packet.WriteBoolean(success);
    }
}
