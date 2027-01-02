using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Moderation;

namespace Plus.Communication.Packets.Incoming.Moderation;

/// <summary>Fields: data of the picture, room, maker, message and furni. The server reads the picture and its maker from the furni itself.</summary>
internal sealed class CallForHelpFromSelfieEvent(IModeratorTicketService tickets) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        packet.ReadString();
        var roomId = packet.ReadInt();
        packet.ReadInt();
        var message = ReportChatReader.ReadMessage(packet);
        tickets.SubmitPicture(session, roomId, packet.ReadInt(), 0, message, ReportSource.Selfie);

        return Task.CompletedTask;
    }
}
