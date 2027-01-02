using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items.Rentals;

namespace Plus.Communication.Packets.Incoming.Catalog;

internal sealed class GetRentOrBuyoutOfferEvent(IFurniRentalService rentals) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        rentals.ShowOffer(session, packet.ReadBool(), packet.ReadString(), packet.ReadBool());

        return Task.CompletedTask;
    }
}

internal sealed class ExtendRentOrBuyoutFurniEvent(IFurniRentalService rentals) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        var isWall = packet.ReadBool();

        if (packet.ReadInt() is > 0 and var itemId) {
            rentals.ConfirmPlaced(session, isWall, (uint)itemId, packet.ReadBool());
        }

        return Task.CompletedTask;
    }
}

internal sealed class ExtendRentOrBuyoutStripItemEvent(IFurniRentalService rentals) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        if (packet.ReadInt() is > 0 and var itemId) {
            rentals.ConfirmOwned(session, (uint)itemId, packet.ReadBool());
        }

        return Task.CompletedTask;
    }
}
