using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Helpers;

namespace Plus.Communication.Packets.Outgoing.Help;

/// <summary>Whether the player can ask for help or report a player now. The pending ticket follows only when there is one.</summary>
public sealed class GuideReportingStatusComposer(GuideReportingStatus status, PendingHelpTicket? ticket = null) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.GuideReportingStatusComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteInteger((int)status);

        if (ticket == null) {
            return;
        }

        packet.WriteInteger((int)ticket.Type);
        packet.WriteInteger(ticket.SecondsAgo);
        packet.WriteBoolean(ticket.IsHelper);

        // The client reads no other player in a bully report that the receiver reviews.
        if (ticket is { Type: HelpRequestType.BullyReport, IsHelper: true }) {
            return;
        }

        packet.WriteString(ticket.Name);
        packet.WriteString(ticket.Figure);

        if (ticket.Type == HelpRequestType.Help) {
            packet.WriteString(ticket.Description);
        }
        else if (ticket.Type == HelpRequestType.BullyReport) {
            packet.WriteString(ticket.RoomName);
        }
    }
}
