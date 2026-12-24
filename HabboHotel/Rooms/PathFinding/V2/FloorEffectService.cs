using Plus.Communication.Packets.Outgoing.Rooms.Avatar;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.GameClients;

namespace Plus.HabboHotel.Rooms.PathFinding;

/// <param name="random">Returns a number from 0 to the given bound, exclusive.</param>
public sealed class FloorEffectService(Room room, Action<GameClient> progressSwim, Func<int, int>? random = null)
{
    /// <param name="lastStep">Whether the step onto the tile ends the walk.</param>
    public void Apply(RoomUser actor, int x, int y, SurfaceRef? surface = null, bool lastStep = true)
    {
        // A rider keeps the riding effect: water and skates do not replace it.
        if (actor.IsBot || actor.RidingHorse) {
            return;
        }

        var client = actor.GetClient();
        var habbo = client?.GetHabbo();

        if (habbo?.Effects == null) {
            return;
        }

        try {
            var value = EffectValue(x, y, surface, actor.Movement.SupportZ);

            Item? ice = null;

            if (value == 3) {
                ice = Top(x, y, surface, actor.Movement.SupportZ, InteractionType.IceSkates);
            }

            var waterEffect = value == 1 ? Top(x, y, surface, actor.Movement.SupportZ, InteractionType.Pool)?.Definition.EffectId ?? 0 : 0;

            var currentRoom = habbo.CurrentRoom;
            var iceEffect = room.UpdateIceTag(actor, ice);

            if (!ReferenceEquals(habbo.CurrentRoom, currentRoom)) {
                return;
            }

            if (value > 0 && habbo.Effects.CurrentEffect == 0) {
                actor.CurrentItemEffect = ItemEffectType.None;
            }

            var kind = ByteToItemEffectEnum.Parse(value);

            if (!lastStep && actor.CurrentItemEffect == ItemEffectType.Snowboard && JumpAt(x, y)) {
                room.SendPacket(new ActionComposer(actor.VirtualId, (random ?? Random.Shared.Next)(2) == 0 ? 8 : 9));
            }

            var effect = kind == ItemEffectType.Iceskates && iceEffect >= 0 ? iceEffect : waterEffect > 0 ? waterEffect : EffectId(kind, habbo.Gender);
            var entered = kind != actor.CurrentItemEffect;

            if (!entered && (kind != ItemEffectType.Swim && iceEffect < 0 || habbo.Effects.CurrentEffect == effect)) {
                return;
            }

            habbo.Effects.ApplyEffect(effect);
            actor.CurrentItemEffect = kind;

            if (entered && kind == ItemEffectType.Swim) {
                progressSwim(client!);
            }
        }
        catch { }
    }

    // A snowboarder crossing a jump does an ollie or a 360 at random.
    private bool JumpAt(int x, int y) => room.GetGameMap().GetCoordinatedItems(new(x, y))
        .Any(item => item.Definition.InteractionType == InteractionType.SnowboardJump);

    // K=1 reads the legacy tile map. A layered surface takes the effect of its highest owned item,
    // so skates under a deck do not apply on the deck; a walk magic surface has none (as legacy).
    private byte EffectValue(int x, int y, SurfaceRef? surface, double z)
    {
        var map = room.GetGameMap();
        var grid = map.Navigation?.Grid;
        var slot = SurfaceContacts.ContactSlot(grid, x, y, surface, z);

        if (slot < 0) {
            return map.EffectMap[x, y];
        }

        if (grid!.Kind[slot] == SurfaceKind.WalkMagic) {
            return 0;
        }

        var top = SurfaceContacts.Filter(grid, x, y, slot, map.GetAllRoomItemForSquare(x, y)).MaxBy(item => item.TotalHeight);

        return top != null ? ItemEffect(top.Definition.InteractionType)
            : map.Model.SqState[x, y] == SquareState.Pool ? (byte)6 : (byte)0;
    }

    // The same item→effect codes the legacy map writes (Gamemap.AddItemToMap); the legacy code stays untouched.
    private static byte ItemEffect(InteractionType interaction) => interaction switch
    {
        InteractionType.Pool => 1,
        InteractionType.NormalSkates => 2,
        InteractionType.IceSkates => 3,
        InteractionType.Lowpool => 4,
        InteractionType.Haloweenpool => 5,
        InteractionType.SnowboardSlope => 7,
        _ => 0
    };

    private Item? Top(int x, int y, SurfaceRef? surface, double z, InteractionType type)
    {
        var grid = room.GetGameMap().Navigation?.Grid;
        var slot = SurfaceContacts.ContactSlot(grid, x, y, surface, z);

        return SurfaceContacts.Filter(grid, x, y, slot, room.GetGameMap().GetCoordinatedItems(new(x, y)))
            .OrderByDescending(item => item.TotalHeight).FirstOrDefault(item => item.Definition.InteractionType == type);
    }

    private static int EffectId(ItemEffectType kind, string gender) => kind switch
    {
        ItemEffectType.Iceskates => gender == "M" ? 38 : 39,
        ItemEffectType.Normalskates => gender == "M" ? 55 : 56,
        ItemEffectType.Swim => 29,
        ItemEffectType.SwimLow => 30,
        ItemEffectType.SwimHalloween => 37,
        ItemEffectType.Snowboard => 97,
        _ => 0
    };
}
