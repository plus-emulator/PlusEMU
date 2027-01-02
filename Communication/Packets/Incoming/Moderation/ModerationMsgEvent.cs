using Plus.Communication.Attributes;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Moderation;
using Plus.HabboHotel.Permissions;

namespace Plus.Communication.Packets.Incoming.Moderation;

/// <summary>Fields: player, text, two empty texts, topic and, when the message is about a report, the report.</summary>
[RequiresPermission(PermissionKeys.ModerationAlert)]
internal sealed class ModerationMsgEvent(IModeratorActionService moderation, IModeratorTicketService tickets) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        var userId = packet.ReadInt();
        var message = packet.ReadString();
        var reportId = 0;

        if (packet.HasDataRemaining()) {
            packet.ReadString();
            packet.ReadString();
            packet.ReadInt();
            reportId = packet.HasDataRemaining() ? packet.ReadInt() : 0;
        }

        if (!tickets.Reply(session, reportId, userId, message)) {
            moderation.Message(session, userId, message);
        }

        return Task.CompletedTask;
    }
}
