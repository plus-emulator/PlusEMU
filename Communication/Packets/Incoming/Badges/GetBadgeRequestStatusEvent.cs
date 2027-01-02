using Plus.HabboHotel.Badges;
using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Incoming.Badges;

internal sealed class GetBadgeRequestStatusEvent(IBadgeInformationService badges) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        badges.ShowRequest(session, packet.ReadString());

        return Task.CompletedTask;
    }
}
