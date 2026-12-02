using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items.Wired.Modern;
using Plus.HabboHotel.Items.Wired.Modern.Actions;
using Plus.HabboHotel.Items.Wired.Runtime;
using Plus.HabboHotel.Rooms;
using Plus.Plugin.Protocol;

namespace Plus.HabboHotel.Items.Plugins;

/// <summary>
/// Applies the actions of a furni interaction of a plugin. Each action is checked like a value from a client, then applied with the
/// function that the hotel uses for the same thing. Team and score actions are for Wired boxes only.
/// </summary>
internal static class PluginFurniActions
{
    private const int LargestEffect = 99_999;
    private const int LargestHandItem = 99_999;

    // The style and width of the bubble that a Show Message box has before its first save.
    private const int MessageStyle = 202;
    private const int MessageWidth = -1;

    /// <summary>Returns how many actions were applied. A list with more than <see cref="WiredLimits.MostActions"/> actions is not applied at all.</summary>
    public static int Apply(Room room, PluginInteraction interaction, IReadOnlyList<WiredAction> actions)
    {
        if (actions.Count > WiredLimits.MostActions) {
            return 0;
        }

        var applied = 0;

        foreach (var action in actions) {
            if (Run(room, interaction, action)) {
                applied++;
            }
        }

        return applied;
    }

    private static bool Run(Room room, PluginInteraction interaction, in WiredAction action)
    {
        switch (action.Kind) {
            case WiredActionKind.Teleport:
                if (Avatar(room, action.Avatar) is not { } traveller || Furni(room, action.Furni) is not { IsFloorItem: true } target) {
                    return false;
                }

                room.GetGameMap().TeleportToItem(traveller, target);

                return true;
            case WiredActionKind.MoveAvatar:
                return Avatar(room, action.Avatar) is { } walker && room.GetGameMap().ValidTile(action.X, action.Y)
                    && WiredRoomOperations.RelocateAvatar(room, walker, action.X, action.Y, slide: true);
            case WiredActionKind.SetState:
                if (Furni(room, action.Furni) is not { } switched || action.Text.Length > WiredLimits.LongestState
                    || !PluginStates.MaySet(switched, action.Text, interaction.PluginId)) {
                    return false;
                }

                switched.LegacyDataString = action.Text;
                switched.UpdateState();

                return true;
            case WiredActionKind.MoveFurni:
                return Furni(room, action.Furni) is { IsFloorItem: true } moved && room.GetGameMap().ValidTile(action.X, action.Y) && action.Number is >= -1 and <= 7
                    && WiredRoomOperations.MoveItem(room, moved, action.X, action.Y, action.Number < 0 ? null : action.Number);
            case WiredActionKind.Effect:
                if (Avatar(room, action.Avatar) is not { } glowing || action.Number is < 0 or > LargestEffect) {
                    return false;
                }

                glowing.ApplyEffect(action.Number);

                return true;
            case WiredActionKind.HandItem:
                if (Avatar(room, action.Avatar) is not { } carrier || action.Number is < 0 or > LargestHandItem) {
                    return false;
                }

                carrier.CarryItem(action.Number);

                return true;
            case WiredActionKind.Whisper or WiredActionKind.Say:
                return Avatar(room, action.Avatar) is { } speaker && action.Text.Length is > 0 and <= WiredLimits.LongestText
                    && Show(room, speaker, action.Text, action.Kind == WiredActionKind.Say);
            case WiredActionKind.Alert:
                if (Avatar(room, action.Avatar)?.GetClient() is not { } client || action.Text.Length is 0 or > WiredLimits.LongestText) {
                    return false;
                }

                client.SendNotification(action.Text);

                return true;
            case WiredActionKind.FireTrigger:
                var avatar = action.Avatar == 0 ? null : Avatar(room, action.Avatar);
                var furni = action.Furni == 0 ? null : Furni(room, action.Furni);

                return action.Text.StartsWith(interaction.PluginId + "_", StringComparison.Ordinal) && (action.Avatar == 0 || avatar != null)
                    && (action.Furni == 0 || furni != null) && room.GetWired().FirePluginTrigger(action.Text, avatar, furni, action.Number);
            case WiredActionKind.Collision:
                return Avatar(room, action.Avatar) is { } hit && Furni(room, action.Furni) is { } obstacle
                    && room.GetWired().Dispatch(new(WiredEventKind.Collision) { Actor = hit, EventItem = obstacle });
            default:
                return false;
        }
    }

    /// <summary>A whisper goes to the avatar's player only. Said text goes to the room, as a Show Message box does it.</summary>
    private static bool Show(Room room, RoomUser speaker, string text, bool toRoom)
    {
        var packet = new WiredChatComposer(speaker.VirtualId, speaker.VirtualId, text, MessageStyle, MessageWidth, !toRoom);

        if (toRoom) {
            room.SendChat(receiver => packet with { ReceiverVirtualId = receiver });

            return true;
        }

        if (speaker.GetClient() is not { } client) {
            return false;
        }

        client.Send(packet);

        return true;
    }

    private static RoomUser? Avatar(Room room, int virtualId) =>
        room.GetRoomUserManager().GetRoomUserByVirtualId(virtualId) is { } user && user.IsAttachedTo(room) ? user : null;

    private static Item? Furni(Room room, int id) => id > 0 && room.GetRoomItemHandler().GetItem((uint)id) is { IsTemporary: false } item ? item : null;
}
