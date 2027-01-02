using Plus.HabboHotel.Catalog.LimitedSales;
using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Outgoing.Catalog;

public sealed class LimitedOfferAppearingNextComposer(LimitedOfferNews news) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.LimitedOfferAppearingNextComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteInteger(news.SecondsLeft);
        packet.WriteInteger(news.PageId);
        packet.WriteInteger(news.OfferId);
        packet.WriteString(news.ProductType);
    }
}

public sealed class LtdRaffleEnteredComposer(string className) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.LtdRaffleEnteredComposer;

    public void Compose(IOutgoingPacket packet) => packet.WriteString(className);
}

public sealed class LtdRaffleResultComposer(string className, RaffleOutcome outcome) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.LtdRaffleResultComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteString(className);
        packet.WriteByte((byte)outcome);
    }
}

public sealed class LimitedEditionSoldOutComposer : IServerPacket
{
    public uint MessageId => ServerPacketHeader.LimitedEditionSoldOutComposer;

    public void Compose(IOutgoingPacket packet) { }
}
