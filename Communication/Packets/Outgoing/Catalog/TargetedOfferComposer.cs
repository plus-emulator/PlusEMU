using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Catalog.TargetedOffers;

namespace Plus.Communication.Packets.Outgoing.Catalog;

public sealed class TargetedOfferComposer(TargetedOfferSnapshot offer) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.TargetedOfferComposer;

    public void Compose(IOutgoingPacket packet) => throw new NotImplementedException();
}
