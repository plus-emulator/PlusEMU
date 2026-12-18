using Plus.Communication.Packets.Outgoing.Rooms.Avatar;
using Plus.HabboHotel.Items;

namespace Plus.HabboHotel.Rooms.PathFinding;

// A player on an effect furni, such as the Gym Trampoline, wears its effect, just like Habbo. The furni shows 1 from the last walk on
// to the next walk off and hides the hand item of the player in between. Bots and pets change nothing.
internal static class EffectFurni
{
    private static readonly Dictionary<string, string> Achievements = new(StringComparer.Ordinal)
    {
        ["olympics_c16_trampoline"] = "ACH_Trampolinist",
        ["olympics_c16_treadmill"] = "ACH_Jogger",
        ["olympics_c16_crosstrainer"] = "ACH_CrossTrainer"
    };

    private static bool IsEffectFurni(Item item) => item.Definition.InteractionType == InteractionType.Effect && item.Definition.EffectId > 0;

    private static bool IsPlayer(RoomUser user) => !user.IsBot && user.Temporary == null;

    // Runs in the tick that announces the step. A step that stays on the same furni is no walk off and no walk on.
    internal static void Step(Room room, RoomUser user, IReadOnlyCollection<Item> origin, IReadOnlyCollection<Item> landing)
    {
        if (!IsPlayer(user)) {
            return;
        }

        foreach (var item in origin) {
            if (IsEffectFurni(item) && !landing.Contains(item)) {
                WalkOff(room, user, item);
            }
        }

        foreach (var item in landing) {
            if (IsEffectFurni(item) && !origin.Contains(item)) {
                WalkOn(room, user, item);
            }
        }
    }

    private static void WalkOn(Room room, RoomUser user, Item item)
    {
        SetState(room, item, "1");
        HideHandItem(user);
        user.EffectAfterStatus = item.Definition.EffectId;
        user.EffectFurniSince = room.InteractionClock.GetUtcNow();
    }

    // The data and the hand item change only when the furni still shows 1, or when the user has a hidden hand item.
    private static void WalkOff(Room room, RoomUser user, Item item)
    {
        if (item.LegacyDataString == "1") {
            SetState(room, item, "0");
            ShowHandItem(room, user);
        }
        else if (user.HiddenHandItem != null) {
            ShowHandItem(room, user);
        }

        EndEffect(user, item);

        if (user.EffectFurniSince is { } since && Achievements.TryGetValue(item.Definition.ItemName, out var achievement)
            && (int)(room.InteractionClock.GetUtcNow() - since).TotalMinutes is var minutes and > 0) {
            user.AchievementAfterStatus = (achievement, minutes);
        }

        user.EffectFurniSince = null;
    }

    // A player moved or picked the furni. The hand item stays hidden and is lost, and no achievement is given.
    internal static void Moved(Room room, Item item, IReadOnlyCollection<RoomUser> before, IReadOnlyCollection<RoomUser> after)
    {
        if (!IsEffectFurni(item)) {
            return;
        }

        var left = before.Where(user => IsPlayer(user) && !after.Contains(user)).ToList();
        var reached = after.Where(user => IsPlayer(user) && !before.Contains(user)).ToList();

        if (left.Count > 0) {
            SetState(room, item, "0");
        }

        foreach (var user in left) {
            EndEffect(user, item);
            user.HiddenHandItem = null;
            user.EffectFurniSince = null;
        }

        if (reached.Count > 0) {
            SetState(room, item, "1");
        }

        foreach (var user in reached) {
            HideHandItem(user);
            user.EffectAfterStatus = item.Definition.EffectId;
        }
    }

    internal static void PickedUp(Room room, Item item)
    {
        if (!IsEffectFurni(item)) {
            return;
        }

        foreach (var user in UsersOn(room, item)) {
            if (IsPlayer(user)) {
                EndEffect(user, item);
                user.HiddenHandItem = null;
                user.EffectFurniSince = null;
            }
        }

        // The furni leaves the room silently at 0, so it comes back at 0.
        item.LegacyDataString = "0";
    }

    // The others see the furni go back to 0 and no hand item. The effect does not come back with the next room entry.
    internal static void Leave(Room room, RoomUser user)
    {
        if (!IsPlayer(user)) {
            return;
        }

        foreach (var item in SurfaceContacts.Of(room, user, room.GetGameMap().GetCoordinatedItems(new(user.X, user.Y)))) {
            if (!IsEffectFurni(item)) {
                continue;
            }

            if (item.LegacyDataString == "1") {
                SetState(room, item, "0");
                room.SendPacket(new CarryObjectComposer(user.VirtualId, 0));
            }

            if (user.GetClient()?.GetHabbo()?.Effects is { } effects && effects.CurrentEffect == item.Definition.EffectId) {
                effects.CurrentEffect = 0;
            }
        }

        user.HiddenHandItem = null;
        user.EffectFurniSince = null;
        user.EffectAfterStatus = null;
        user.AchievementAfterStatus = null;
    }

    // The effect goes out after the status update of the tick, and a dance goes on.
    internal static void AfterStatus(Room room, RoomUser user)
    {
        if (user.EffectAfterStatus is { } effect) {
            user.EffectAfterStatus = null;

            if (user.GetClient()?.GetHabbo()?.Effects is { } effects && effects.CurrentEffect != effect) {
                effects.ApplyEffect(effect, 0, stopsDance: false);
            }
        }

        if (user.AchievementAfterStatus is { } achievement && user.GetClient() is { } client) {
            user.AchievementAfterStatus = null;
            room.Achievements.ProgressAchievement(client, achievement.Group, achievement.Amount);
        }
    }

    // A user on an effect furni who wears its effect cannot take the effect off.
    internal static bool HoldsEffect(Room room, RoomUser user)
        => user.CurrentEffect > 0 && room.GetGameMap() is { } map
            && SurfaceContacts.Of(room, user, map.GetCoordinatedItems(new(user.X, user.Y)))
                .Any(item => IsEffectFurni(item) && item.Definition.EffectId == user.CurrentEffect);

    internal static List<RoomUser> UsersOn(Room room, Item item)
        => [.. room.GetRoomUserManager().GetUserList().Where(user => user.X == item.GetX && user.Y == item.GetY
            || item.GetAffectedTiles.Values.Any(tile => tile.X == user.X && tile.Y == user.Y))];

    private static void SetState(Room room, Item item, string state)
    {
        if (item.LegacyDataString == state) {
            return;
        }

        item.LegacyDataString = state;
        room.SendObjectData(item, state, false);
    }

    private static void HideHandItem(RoomUser user)
    {
        if (user.CarryItemId <= 0) {
            return;
        }

        user.HiddenHandItem = (user.CarryItemId, user.CarryTimer);
        user.CarryItem(0);
    }

    private static void ShowHandItem(Room room, RoomUser user)
    {
        if (user.HiddenHandItem is { } hidden) {
            user.HiddenHandItem = null;
            user.CarryItemId = hidden.Item;
            user.CarryTimer = hidden.Ticks;
        }

        room.SendPacket(new CarryObjectComposer(user.VirtualId, user.CarryItemId));
    }

    private static void EndEffect(RoomUser user, Item item)
    {
        if ((user.EffectAfterStatus ?? user.CurrentEffect) == item.Definition.EffectId) {
            user.EffectAfterStatus = 0;
        }
    }
}
