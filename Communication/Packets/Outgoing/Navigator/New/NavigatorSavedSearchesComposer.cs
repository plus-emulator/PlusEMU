using System.Collections.Immutable;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Navigator;

namespace Plus.Communication.Packets.Outgoing.Navigator.New;

public sealed class NavigatorSavedSearchesComposer(ImmutableArray<NavigatorSavedSearch> searches) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.NavigatorSavedSearchesComposer;

    public void Compose(IOutgoingPacket packet) => throw new NotImplementedException();
}
