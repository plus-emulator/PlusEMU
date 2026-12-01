using Plus.Plugin;

namespace Examples.CollisionWired;

public sealed class CollisionWiredPlugin : PluginBase;

public static class Tiles
{
    /// <summary>0 for the same tile, 1 for tiles next to each other, also on a diagonal.</summary>
    public static int Distance(Tile a, Tile b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));

    /// <summary>The distance from a tile to the nearest tile that the furni covers.</summary>
    public static int Distance(Tile tile, FurniInfo furni)
    {
        var x = Math.Max(0, Math.Max(furni.Tile.X - tile.X, tile.X - (furni.Tile.X + furni.Width - 1)));
        var y = Math.Max(0, Math.Max(furni.Tile.Y - tile.Y, tile.Y - (furni.Tile.Y + furni.Length - 1)));

        return Math.Max(x, y);
    }
}

[WiredTrigger("collision_avatars_meet", MatchSlot = DistanceSlot)]
[FurniDefinition("collision_avatars_meet", PublicName = "Trigger: avatars meet")]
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
        if (await rooms.SnapshotAsync(e.RoomId) is not { } room) {
            return;
        }

        foreach (var other in room.Avatars.Where(avatar => avatar.Id != e.Avatar)) {
            var distance = Tiles.Distance(e.To, other.Tile);

            if (distance > 1 || Tiles.Distance(e.From, other.Tile) <= 1) {
                continue;
            }

            await rooms.FireTriggerAsync<AvatarsMeet>(e.RoomId, e.Avatar, key: distance);
            await rooms.FireTriggerAsync<AvatarsMeet>(e.RoomId, other.Id, key: distance);
        }
    }
}

[WiredCondition("collision_actor_near_avatar", Needs = HookContext.Actor | HookContext.RoomAvatars)]
[FurniDefinition("collision_actor_near_avatar", PublicName = "Condition: actor near an avatar")]
public sealed class ActorNearAvatar : IWiredCondition
{
    private static readonly NumberField MaxTiles = new("Tiles away at most", 0, 0, 5, 1);
    private static readonly CheckField CountBots = new("Count bots and pets", 1, false);

    public WiredEditor Editor => WiredEditor.Form(MaxTiles, CountBots);

    public bool Check(WiredHook hook)
    {
        var maxTiles = hook.Settings.Number(MaxTiles.Slot, MaxTiles.Default);
        var countBots = hook.Settings.Number(CountBots.Slot) == 1;

        return hook.Actor is { } actor && hook.Avatars.Any(other =>
            other.Id != actor.Id && (countBots || !other.IsBot) && Tiles.Distance(actor.Tile, other.Tile) <= maxTiles);
    }
}

/// <summary>Raises the collision trigger of the hotel for each avatar on or next to a picked furni.</summary>
[WiredEffect("collision_hit_picked", Needs = HookContext.PickedFurni | HookContext.AvatarsOnPicked | HookContext.AvatarsNearPicked)]
[FurniDefinition("collision_hit_picked", PublicName = "Effect: collide with picked furni")]
public sealed class HitPickedFurni : IWiredEffect
{
    public WiredEditor Editor => WiredEditor.Form(new FurniPickerField("Furni", 20), new DelayField("Delay"));

    public void Run(WiredHook hook, RoomActions actions)
    {
        foreach (var furni in hook.PickedFurni) {
            foreach (var avatar in hook.Avatars.Where(avatar => Tiles.Distance(avatar.Tile, furni) <= 1)) {
                actions.Collision(avatar.Id, furni.Id);
            }
        }
    }
}
