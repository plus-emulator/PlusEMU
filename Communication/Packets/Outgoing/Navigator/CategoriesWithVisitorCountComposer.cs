using System.Collections.Immutable;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Navigator;

namespace Plus.Communication.Packets.Outgoing.Navigator;

public sealed class CategoriesWithVisitorCountComposer(ImmutableArray<NavigatorCategoryUserCount> counts) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.CategoriesWithVisitorCountComposer;

    public void Compose(IOutgoingPacket packet) => throw new NotImplementedException();
}
