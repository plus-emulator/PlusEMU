using Plus.Communication.Attributes;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Moderation;
using Plus.HabboHotel.Permissions;

namespace Plus.Communication.Packets.Incoming.Moderation;

/// <summary>Fields: the report, the other reports of its bundle and the topic.</summary>
[RequiresPermission(PermissionKeys.ModerationTool)]
internal sealed class CloseIssueDefaultActionEvent(IModeratorTicketService tickets) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        var reportId = packet.ReadInt();
        var count = packet.ReadInt();

        if (count < 0 || (long)count * sizeof(int) > packet.Buffer.Length) {
            return Task.CompletedTask;
        }

        var others = new int[count];

        for (var index = 0; index < count; index++) {
            others[index] = packet.ReadInt();
        }

        return tickets.CloseWithNextSanction(session, reportId, others, packet.ReadInt());
    }
}
