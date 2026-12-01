using Plus.Plugin;

namespace Examples.CollisionWired;

public sealed class CollisionWiredPlugin : PluginBase;

public static class Tiles
{
    /// <summary>0 for the same tile, 1 for tiles next to each other, also on a diagonal.</summary>
    public static int Distance(Tile a, Tile b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
}

[WiredTrigger("collision_avatars_meet", MatchSlot = AvatarsMeet.DistanceSlot)]
public sealed class AvatarsMeet : IWiredTrigger
{
    public const int DistanceSlot = 0;

    public WiredEditor Editor => WiredEditor.Form(
        new ChoiceField("Two avatars meet", DistanceSlot, ["on the same tile", "on tiles next to each other"], 1));
}

/// <summary>Fires the trigger for both avatars when a player walks up to another avatar.</summary>
public sealed class MeetFinder(IRooms rooms) : IEventHandler<PlayerStepped>
{
    public async ValueTask HandleAsync(PlayerStepped e, EventContext context)
    {
        var room = await rooms.SnapshotAsync(e.RoomId);
        var walker = room?.Avatars.FirstOrDefault(avatar => avatar.PlayerId == e.Player.Id);

        if (room == null || walker == null) {
            return;
        }

        foreach (var other in room.Avatars.Where(avatar => avatar.Id != walker.Id)) {
            var distance = Tiles.Distance(e.To, other.Tile);

            if (distance > 1 || Tiles.Distance(e.From, other.Tile) <= 1) {
                continue;
            }

            await rooms.FireTriggerAsync<AvatarsMeet>(e.RoomId, walker.Id, key: distance);
            await rooms.FireTriggerAsync<AvatarsMeet>(e.RoomId, other.Id, key: distance);
        }
    }
}

[WiredCondition("collision_actor_near_avatar", Needs = HookContext.Actor | HookContext.RoomAvatars)]
public sealed class ActorNearAvatar : IWiredCondition
{
    private const int TilesSlot = 0;
    private const int BotsSlot = 1;

    public WiredEditor Editor => WiredEditor.Form(
        new NumberField("Tiles away at most", TilesSlot, 0, 5, 1),
        new CheckField("Count bots and pets", BotsSlot, false));

    public bool Check(WiredHook hook)
    {
        var tiles = hook.Settings.Numbers[TilesSlot];
        var countBots = hook.Settings.Numbers[BotsSlot] == 1;

        return hook.Actor is { } actor && hook.Avatars.Any(other =>
            other.Id != actor.Id && (countBots || !other.IsBot) && Tiles.Distance(actor.Tile, other.Tile) <= tiles);
    }
}

/// <summary>Raises the collision trigger of the hotel for each avatar on or next to a picked furni.</summary>
[WiredEffect("collision_hit_picked", Needs = HookContext.PickedFurni | HookContext.AvatarsNearPicked)]
public sealed class HitPickedFurni : IWiredEffect
{
    public WiredEditor Editor => WiredEditor.Form(new FurniPickerField("Furni", 20), new DelayField("Delay"));

    public void Run(WiredHook hook, RoomActions actions)
    {
        foreach (var furni in hook.PickedFurni) {
            foreach (var avatar in hook.Avatars.Where(avatar => Tiles.Distance(avatar.Tile, furni.Tile) <= 1)) {
                actions.Collision(avatar.Id, furni.Id);
            }
        }
    }
}
