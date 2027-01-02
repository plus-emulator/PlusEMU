using Plus.Communication.Packets.Outgoing.Catalog;
using Plus.HabboHotel.Catalog;
using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Outgoing.Quests;

public sealed class SeasonalCalendarDailyOfferComposer(int pageId, CatalogOfferSnapshot offer) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.SeasonalCalendarDailyOfferComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteInteger(pageId);
        CatalogOfferWriter.Write(packet, offer);
    }
}
