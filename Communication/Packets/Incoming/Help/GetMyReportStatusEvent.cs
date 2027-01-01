using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Moderation;

namespace Plus.Communication.Packets.Incoming.Help;

internal sealed class GetMyReportStatusEvent(IModeratorTicketService tickets) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        tickets.ShowOwn(session);

        return Task.CompletedTask;
    }
}
