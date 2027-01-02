using Plus.HabboHotel.Badges;
using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Incoming.Badges;

internal sealed class GetBadgeInfoEvent(IBadgeInformationService badges) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        badges.ShowInfo(session, packet.ReadString());

        return Task.CompletedTask;
    }
}
