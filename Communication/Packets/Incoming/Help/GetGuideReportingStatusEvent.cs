using Plus.Communication.Packets.Outgoing.Help;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Helpers;

namespace Plus.Communication.Packets.Incoming.Help;

/// <summary>Asks whether a request or report of the player is still open, before the help window opens.</summary>
internal sealed class GetGuideReportingStatusEvent(IHelpService help, IChatReviewService reviews) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        var ticket = help.PendingTicket(session) ?? reviews.PendingTicket(session);
        session.Send(new GuideReportingStatusComposer(ticket == null ? GuideReportingStatus.Free : GuideReportingStatus.Pending, ticket));

        return Task.CompletedTask;
    }
}
