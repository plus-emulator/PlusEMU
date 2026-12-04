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

/// <summary>
/// Fires the trigger for both avatars when a player walks up to another player.
/// It keeps the tiles of the players of each room from their steps, so a step makes no call.
/// It reads a room once, at the first step in it, for the players who stand still.
/// </summary>
public sealed class MeetFinder(IRooms rooms) : IEventHandler<PlayerStepped>, IEventHandler<PlayerLeftRoom>
{
    private readonly Dictionary<RoomId, Dictionary<PlayerId, (AvatarId Avatar, Tile Tile)>> _players = [];

    public async ValueTask HandleAsync(PlayerStepped e, EventContext context)
    {
        if (!_players.TryGetValue(e.RoomId, out var room)) {
            room = await PlayersInAsync(e.RoomId);
            _players[e.RoomId] = room;
        }

        room[e.Player.Id] = (e.Avatar, e.To);

        foreach (var (player, other) in room) {
            var distance = Tiles.Distance(e.To, other.Tile);

            if (player == e.Player.Id || distance > 1 || Tiles.Distance(e.From, other.Tile) <= 1) {
                continue;
            }

            await rooms.FireTriggerAsync<AvatarsMeet>(e.RoomId, e.Avatar, key: distance);
            await rooms.FireTriggerAsync<AvatarsMeet>(e.RoomId, other.Avatar, key: distance);
        }
    }

    /// <summary>A player also leaves the room when they log out.</summary>
    public ValueTask HandleAsync(PlayerLeftRoom e, EventContext context)
    {
        if (_players.TryGetValue(e.RoomId, out var room) && room.Remove(e.Player.Id) && room.Count == 0) {
            _players.Remove(e.RoomId);
        }

        return ValueTask.CompletedTask;
    }

    private async ValueTask<Dictionary<PlayerId, (AvatarId Avatar, Tile Tile)>> PlayersInAsync(RoomId roomId)
    {
        var snapshot = await rooms.SnapshotAsync(roomId);

        return snapshot?.Avatars.Where(avatar => avatar.PlayerId != null).ToDictionary(avatar => avatar.PlayerId!.Value, avatar => (avatar.Id, avatar.Tile)) ?? [];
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

    /// <summary>An answer holds at most this many actions. One more would stop the whole effect.</summary>
    private const int MostActions = 256;

    public void Run(WiredHook hook, RoomActions actions)
    {
        var hits = hook.PickedFurni
            .SelectMany(furni => hook.Avatars.Where(avatar => Tiles.Distance(avatar.Tile, furni) <= 1).Select(avatar => (avatar, furni)))
            .Take(MostActions);

        foreach (var (avatar, furni) in hits) {
            actions.Collision(avatar.Id, furni.Id);
        }
    }
}
