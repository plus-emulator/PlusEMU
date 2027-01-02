using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Moderation;

namespace Plus.Communication.Packets.Incoming.Moderation;

/// <summary>Fields: data of the photo, room, maker, topic, furni, name and e-mail. The server reads the photo and its maker from the furni itself.</summary>
internal sealed class CallForHelpFromPhotoEvent(IModeratorTicketService tickets) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        packet.ReadString();
        var roomId = packet.ReadInt();
        packet.ReadInt();
        var topicId = packet.ReadInt();
        tickets.SubmitPicture(session, roomId, packet.ReadInt(), topicId, "", ReportSource.Photo);

        return Task.CompletedTask;
    }
}
