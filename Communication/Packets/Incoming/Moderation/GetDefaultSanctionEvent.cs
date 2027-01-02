using Plus.Communication.Attributes;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Moderation.Sanctions;
using Plus.HabboHotel.Permissions;

namespace Plus.Communication.Packets.Incoming.Moderation;

/// <summary>Staff chose a topic and want to see the measure that goes with it. Either the report or the player is -1.</summary>
[RequiresPermission(PermissionKeys.ModerationTool)]
internal sealed class GetDefaultSanctionEvent(IPlayerSanctionService sanctions) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        var reportId = packet.ReadInt();
        var userId = packet.ReadInt();
        sanctions.Preview(session, reportId, userId, packet.ReadInt());

        return Task.CompletedTask;
    }
}
