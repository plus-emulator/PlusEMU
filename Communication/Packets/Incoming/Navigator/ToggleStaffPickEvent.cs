using Plus.Communication.Attributes;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Navigator;
using Plus.HabboHotel.Permissions;

namespace Plus.Communication.Packets.Incoming.Navigator;

[RequiresPermission(PermissionKeys.NavigatorStaffPick)]
internal sealed class ToggleStaffPickEvent(INavigatorManager navigator) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        var roomId = packet.ReadUInt();
        navigator.SetPublic(roomId, !navigator.TryGetFeaturedRoom(roomId, out _));

        return Task.CompletedTask;
    }
}
