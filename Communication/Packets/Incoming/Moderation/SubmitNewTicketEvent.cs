using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Moderation;

namespace Plus.Communication.Packets.Incoming.Moderation;

internal sealed class SubmitNewTicketEvent(IModeratorTicketService tickets) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        var message = ReportChatReader.ReadMessage(packet);
        var category = packet.ReadInt();
        var reportedId = packet.ReadInt();
        var reportedRoomId = packet.ReadInt();
        tickets.Submit(session, new(message, category, reportedId, reportedRoomId, ReportChatReader.ReadChats(packet)));

        return Task.CompletedTask;
    }
}
