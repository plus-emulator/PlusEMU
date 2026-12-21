using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Navigator;

namespace Plus.Communication.Packets.Outgoing.Navigator.New;

public class NavigatorPreferencesComposer(NavigatorWindowPreferences window) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.NavigatorPreferencesComposer;

    public void Compose(IOutgoingPacket packet) => throw new NotImplementedException();
}
