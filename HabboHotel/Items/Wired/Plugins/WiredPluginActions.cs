using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items.Plugins;
using Plus.HabboHotel.Items.Wired.Modern.Actions;
using Plus.HabboHotel.Items.Wired.Runtime;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.Games.Teams;
using Plus.Plugin.Protocol;

namespace Plus.HabboHotel.Items.Wired.Plugins;

/// <summary>
/// Applies the actions of a plugin box. Each action is checked like a value from a client, then applied with the same engine function
/// as the built-in box that does the same thing.
/// </summary>
internal static class WiredPluginActions
{
    private const int LargestEffect = 99_999;
    private const int LargestHandItem = 99_999;
    private const int MostPoints = 1000;

    // The style and width of the bubble that a Show Message box has before its first save.
    private const int MessageStyle = 202;
    private const int MessageWidth = -1;

    /// <summary>Returns how many actions were applied. A list with more than <see cref="WiredLimits.MostActions"/> actions is not applied at all.</summary>
    public static int Apply(WiredRuntimeContext context, WiredPluginEffect box, IReadOnlyList<WiredAction> actions)
    {
        if (actions.Count > WiredLimits.MostActions) {
            return 0;
        }

        var applied = 0;

        foreach (var action in actions) {
            if (Run(context, box, action)) {
                applied++;
            }
        }

        return applied;
    }

    private static bool Run(WiredRuntimeContext context, WiredPluginEffect box, in WiredAction action)
    {
        var room = context.Room;
        var wired = room.GetWired();

        switch (action.Kind) {
            case WiredActionKind.Teleport:
                return Avatar(context, action.Avatar) is { } traveller && Furni(context, action.Furni) is { IsFloorItem: true } target
                    && WiredActionVerbs.Teleport(context, box.Movement, traveller, target, action.Number == 1);
            case WiredActionKind.MoveAvatar:
                return Avatar(context, action.Avatar) is { } walker && room.GetGameMap().ValidTile(action.X, action.Y)
                    && box.Movement.MoveAvatar(context, walker, action.X, action.Y, true, 2);
            case WiredActionKind.SetState:
                return Furni(context, action.Furni) is { } switched && action.Text.Length <= WiredLimits.LongestState
                    && PluginStates.MaySet(switched, action.Text, box.Definition.PluginId) && WiredActionVerbs.WriteState(context, switched, action.Text, @event => wired.Dispatch(@event));
            case WiredActionKind.MoveFurni:
                return Furni(context, action.Furni) is { IsFloorItem: true } moved && room.GetGameMap().ValidTile(action.X, action.Y) && action.Number is >= -1 and <= 7
                    && box.Movement.MoveFurniture(context, moved, action.X, action.Y, action.Number < 0 ? moved.Rotation : action.Number, null);
            case WiredActionKind.Effect:
                if (Avatar(context, action.Avatar) is not { } glowing || action.Number is < 0 or > LargestEffect) {
                    return false;
                }

                glowing.ApplyEffect(action.Number);

                return true;
            case WiredActionKind.HandItem:
                if (Avatar(context, action.Avatar) is not { } carrier || action.Number is < 0 or > LargestHandItem) {
                    return false;
                }

                carrier.CarryItem(action.Number);

                return true;
            case WiredActionKind.Whisper or WiredActionKind.Say:
                var text = action.Text;

                return Avatar(context, action.Avatar) is { } speaker && text.Length is > 0 and <= WiredLimits.LongestText
                    && WiredActionVerbs.ShowMessage(context, speaker, () => text, action.Kind == WiredActionKind.Say, MessageStyle, MessageWidth);
            case WiredActionKind.Alert:
                if (Avatar(context, action.Avatar)?.GetClient() is not { } client || action.Text.Length is 0 or > WiredLimits.LongestText) {
                    return false;
                }

                client.SendNotification(action.Text);

                return true;
            case WiredActionKind.JoinTeam:
                if (Avatar(context, action.Avatar) is not { } joiner || action.Number is < 1 or > 4) {
                    return false;
                }

                room.GetGameManager().Highscores.Invalidate();

                return WiredActionVerbs.JoinTeam(context, joiner, 0, (Team)action.Number, 0);
            case WiredActionKind.LeaveTeam:
                if (Avatar(context, action.Avatar) is not { } leaver) {
                    return false;
                }

                room.GetGameManager().Highscores.Invalidate();

                return WiredActionVerbs.LeaveTeam(context, leaver);
            case WiredActionKind.AddScore:
                return action.X is >= 1 and <= 4 && action.Number is >= -MostPoints and <= MostPoints and not 0
                    && WiredGameState.For(room).GiveScore(room, box.Item.Id, 0, (Team)action.X, action.Number, null, @event => wired.Dispatch(@event));
            case WiredActionKind.FireTrigger:
                var avatar = action.Avatar == 0 ? null : Avatar(context, action.Avatar);
                var furni = action.Furni == 0 ? null : Furni(context, action.Furni);
                var own = action.Text.StartsWith(box.Definition.PluginId + "_", StringComparison.Ordinal);

                return own && (action.Avatar == 0 || avatar != null) && (action.Furni == 0 || furni != null)
                    && wired.FirePluginTrigger(action.Text, avatar, furni, action.Number);
            case WiredActionKind.Collision:
                return Avatar(context, action.Avatar) is { } hit && Furni(context, action.Furni) is { } obstacle
                    && wired.Dispatch(new(WiredEventKind.Collision) { Actor = hit, EventItem = obstacle });
            default:
                return false;
        }
    }

    /// <summary>An avatar that this firing knows and that is in the room now.</summary>
    private static RoomUser? Avatar(WiredRuntimeContext context, int virtualId) =>
        context.UserIdentity.TryGetValue(virtualId, out var user) && user.IsAttachedTo(context.Room)
        && ReferenceEquals(context.Room.GetRoomUserManager().GetRoomUserByVirtualId(virtualId), user) ? user : null;

    /// <summary>A furni of the room that this firing knows and that is still in the room.</summary>
    private static Item? Furni(WiredRuntimeContext context, int id) =>
        id > 0 && context.Room.GetRoomItemHandler().GetItem((uint)id) is { IsTemporary: false } item
        && (!context.FurniIdentity.TryGetValue(item.Id, out var known) || ReferenceEquals(known, item)) ? item : null;
}
