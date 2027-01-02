using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Moderation;

namespace Plus.Communication.Packets.Incoming.Help;

internal sealed class AppealReportEvent(IModeratorTicketService tickets) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        tickets.Appeal(session, packet.ReadInt());

        return Task.CompletedTask;
    }
}
