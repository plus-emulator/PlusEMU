using System.Drawing;
using Plus.HabboHotel.Items.Wired.Configuration;
using Plus.HabboHotel.Items.Wired.Runtime;
using Plus.HabboHotel.Rooms;

namespace Plus.HabboHotel.Items.Wired.Modern.Actions;

/// <summary>Move Furni Towards: furni walk a number of tiles of the shortest path to a user or a furni.</summary>
public static class WiredMoveTowards
{
    public const string Box = "wf_act_move_furni_towards";
    public const int MaxTiles = 100;
    internal const int WorkCapacity = 600_000;

    /// <summary>The save in the form it is stored: [target is a user 0/1, tiles 1..100].</summary>
    public static WiredNativeEditorConfiguration Normalize(WiredNativeEditorConfiguration native)
    {
        var p = native.OwnedIntParams;

        return native with { OwnedIntParams = [p is [0, ..] ? 0 : 1, p.Length > 1 ? Math.Clamp(p[1], 1, MaxTiles) : 1] };
    }

    /// <summary>Moves every furni toward one target, picked at random for the whole run.</summary>
    public static bool Execute(WiredRuntimeContext context, WiredConfiguration config, IReadOnlyList<Item> movers, IReadOnlyList<Item> furni,
        IReadOnlyList<RoomUser> users, Random random, Func<Item, Point, bool> move)
    {
        var toUser = config.IntParams[0] == 1;
        var count = toUser ? users.Count : furni.Count;

        if (count == 0) {
            return false;
        }

        var picked = random.Next(count);
        var target = toUser ? WiredRoomOperations.StandingTile(users[picked]) : new(furni[picked].GetX, furni[picked].GetY);
        var physics = context.Policy.Addons.Physics;
        var collision = WiredRoomMovement.Collision(physics, step: false);
        var moved = false;
        var map = context.Room.GetGameMap();
        var size = new Size(map.Model.MapSizeX, map.Model.MapSizeY);
        var budget = context.Room.GetWired().MoveTowardsWork;

        // Furni that no longer fit in the work of this moment stay, so a room full of them cannot hold up the room. The next run starts with them.
        var first = budget.TakeSkipped();

        for (var index = 0; index < movers.Count; index++) {
            if (budget.IsSpent) {
                budget.Skip(first + index);

                break;
            }

            var item = movers[(first + index) % movers.Count];
            // A furni can carry users along, so every furni looks again.
            var occupied = context.Room.GetRoomUserManager().GetUserList().Select(WiredRoomOperations.StandingTile).ToHashSet();
            var start = new Point(item.GetX, item.GetY);
            var tiles = WiredRoomOperations.Footprint(item, 0, 0, item.Rotation).ToArray();
            var footprint = new Size(tiles.Max(tile => tile.X) + 1, tiles.Max(tile => tile.Y) + 1);
            var path = new WiredMoveTowardsPath(target, toUser, footprint, size,
                tile => WiredRoomOperations.CanMoveItem(context.Room, item, tile.X, tile.Y, item.Rotation, physics?.KeepAltitude == true ? item.GetZ : null,
                    throughUsers: !tiles.Any(cell => occupied.Contains(new(tile.X + cell.X, tile.Y + cell.Y))), collision: collision),
                tile => physics?.KeepAltitude == true ? 0 : tiles.Max(cell => map.ResolvePlacement(tile.X + cell.X, tile.Y + cell.Y, item.Id, collision).PlacementZ));
            var end = path.Walk(start, config.IntParams[1]);
            budget.Spend(path.Work);

            if (end != start) {
                moved |= move(item, end);
            }
        }

        return moved;
    }
}
