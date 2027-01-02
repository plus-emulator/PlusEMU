using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Moderation;

namespace Plus.Communication.Packets.Incoming.Moderation;

internal sealed class CallForHelpFromIMEvent(IModeratorTicketService tickets) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        var message = ReportChatReader.ReadMessage(packet);
        var topicId = packet.ReadInt();
        var reportedId = packet.ReadInt();
        tickets.Submit(session, new(message, topicId, reportedId, 0, ReportChatReader.ReadChats(packet), Source: ReportSource.InstantMessage));

        return Task.CompletedTask;
    }
}
