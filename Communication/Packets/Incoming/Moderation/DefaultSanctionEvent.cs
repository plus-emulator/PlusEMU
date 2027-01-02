using Plus.Communication.Attributes;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Moderation.Sanctions;
using Plus.HabboHotel.Permissions;

namespace Plus.Communication.Packets.Incoming.Moderation;

[RequiresPermission(PermissionKeys.ModerationTool)]
internal sealed class DefaultSanctionEvent(IPlayerSanctionService sanctions) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        var userId = packet.ReadInt();
        var topicId = packet.ReadInt();

        return sanctions.GiveNext(session, userId, topicId, packet.ReadString());
    }
}
