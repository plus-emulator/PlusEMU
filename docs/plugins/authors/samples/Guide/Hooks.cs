using Plus.Plugin;

namespace Guide;

#region chat
[HookOptions(Priority = 10)]
public sealed class NoShouting : IHook<PlayerChatting>
{
    public void Handle(PlayerChatting e)
    {
        if (e.Kind == ChatKind.Shout && e.Text.Length > 20) {
            e.Text = e.Text.ToLowerInvariant();
        }

        if (e.Text.Contains("spam", StringComparison.OrdinalIgnoreCase)) {
            e.Cancel("Please do not spam.");
        }
    }
}
#endregion

#region walk
[PermissionKey("guide.fast_walk", Description = "Walks without the click limit")]
public sealed class ClickLimit : IHook<PlayerWalkRequested>
{
    public void Handle(PlayerWalkRequested e)
    {
        if (!e.Player.Has("guide.fast_walk") && e.SinceLastRequest < TimeSpan.FromMilliseconds(200)) {
            e.Cancel();
        }
    }
}
#endregion

#region queue
public sealed class ThankYou(IPluginQueue queue) : IHook<PlayerChatting>
{
    public void Handle(PlayerChatting e)
    {
        if (e.Text.Equals("thanks", StringComparison.OrdinalIgnoreCase)) {
            // A hook cannot make calls. The queue runs this after the hook has answered.
            queue.Post(async _ => await e.Player.WhisperAsync("You are welcome!"));
        }
    }
}
#endregion

#region entry
[PermissionKey("guide.vip_rooms", Description = "Enters the rooms for VIPs")]
public sealed class VipRooms : IHook<RoomEntering>
{
    public void Handle(RoomEntering e)
    {
        var forVips = e.Room.Name.StartsWith("VIP", StringComparison.OrdinalIgnoreCase);

        if (forVips && e.Room.OwnerId != e.Player.Id && !e.Player.Has("guide.vip_rooms")) {
            e.Cancel("This room is for VIPs.");
        }
    }
}
#endregion
