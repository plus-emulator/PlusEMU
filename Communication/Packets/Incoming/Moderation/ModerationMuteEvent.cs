using Plus.Communication.Attributes;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Moderation;

namespace Plus.Communication.Packets.Incoming.Moderation;

[RequiresPermission(PermissionKeys.ModerationMute)]
internal sealed class ModerationMuteEvent(IModeratorActionService moderation) : IPacketEvent
{
    // The client sends no length. Its only mute action is "Mute 1h".
    internal const int MuteMinutes = 60;

    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        var userId = packet.ReadInt();
        var reason = packet.ReadString();
        // A topic id and an optional issue id follow.
        moderation.Mute(session, userId, MuteMinutes, reason);

        return Task.CompletedTask;
    }
}
