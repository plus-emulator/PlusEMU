using Plus.HabboHotel.Rooms.AI;
using Plus.Communication.Packets.Outgoing.Rooms.AI.Pets;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Rooms.Chat.Pets.Locale;

namespace Plus.HabboHotel.Rooms.PathFinding;

internal sealed class HorseMountService(Room room, RoomNavigation navigation, MovementContext context)
{
    private sealed record PendingMount(RoomUser Horse, long HorseLifetime, long RiderLifetime, IPetLocale Locale, int Effect)
    {
        public (int X, int Y)? Goal { get; set; }
        public bool StepsOntoHorse { get; set; }
        public int Waited { get; set; }
    }

    private sealed record PendingDismount(RoomUser Horse, long HorseLifetime, long RiderLifetime, long RiderSequence, long HorseSequence);

    private sealed record SideStep(long RiderLifetime, int X, int Y, int Facing);

    private const int MaxWalkTicks = 240;

    // Where a rider gets off, as turns from the way the horse faces: left, right, the back corners, the back and then the front.
    private static readonly int[] DismountTurns = [6, 2, 5, 3, 4, 0, 7, 1];

    // Riders whose mount was accepted and who are on the way to the horse.
    private readonly Dictionary<RoomUser, PendingMount> _pending = new();

    // Riders who get off when the step under way ends.
    private readonly Dictionary<RoomUser, PendingDismount> _dismounts = new();

    // Riders who turn to the horse after the step beside it.
    private readonly Dictionary<RoomUser, SideStep> _sideSteps = new();

    /// <param name="finishStep">Whether a rider who gets off during a step ends that step first.</param>
    internal void Ride(RoomUser rider, RoomUser horse, bool mount, IPetLocale locale, int effect = HorseProducts.DefaultRidingEffect, bool finishStep = true)
    {
        var lifetime = horse.Movement.LifetimeId;
        var sequence = horse.Movement.Commands.Read()?.Sequence ?? 0;

        if (!mount && (Rides(rider, horse) || ReferenceEquals(rider.WalkingToHorse, horse))) {
            ShowFigure(horse, false);
        }

        navigation.RunOwner(rider, (actor, discardThrough) =>
        {
            if (!Attached(horse, lifetime)) {
                return;
            }

            if (mount) {
                RequestMount(actor, horse, discardThrough, sequence, locale, effect);
            }
            else {
                RequestDismount(actor, horse, discardThrough, sequence, finishStep);
            }
        });
    }

    internal void DetachPickedUpHorse(RoomUser horse)
    {
        if (!horse.RidingHorse || room.GetRoomUserManager().GetRoomUserByVirtualId(horse.HorseId) is not { } rider) {
            return;
        }

        ShowFigure(horse, false);
        var lifetime = horse.Movement.LifetimeId;
        navigation.RunOwner(rider, (actor, discardThrough) =>
        {
            if (horse.Movement.LifetimeId != lifetime || actor.HorseId != horse.VirtualId) {
                return;
            }

            navigation.CancelThrough(actor, discardThrough);
            GetOff(actor, horse);
        });
    }

    internal void TickPending()
    {
        TurnToHorses();
        FinishDismounts();
        TickMounts();
    }

    private void TickMounts()
    {
        foreach (var (rider, pending) in _pending.ToList()) {
            var present = Present(rider, pending.RiderLifetime) && Attached(pending.Horse, pending.HorseLifetime);

            if (!present || ++pending.Waited >= MaxWalkTicks) {
                Release(rider, pending, true);

                continue;
            }

            if (pending.Goal is not { } goal) {
                if (!pending.Horse.SetStep) {
                    Approach(rider, pending);
                }

                continue;
            }

            if (rider.Movement.HasIntent) {
                if ((rider.GoalX, rider.GoalY) != goal) {
                    Release(rider, pending, true);
                }

                continue;
            }

            if (!NextTo(rider, pending.Horse)) {
                Release(rider, pending, true);
            }
            else if (pending.StepsOntoHorse) {
                pending.StepsOntoHorse = false;
                pending.Goal = (pending.Horse.X, pending.Horse.Y);
                navigation.InteractionStep(rider, pending.Horse.X, pending.Horse.Y);
            }
            else {
                Mount(rider, pending);
            }
        }
    }

    private void RequestMount(RoomUser rider, RoomUser horse, long riderSequence, long horseSequence, IPetLocale locale, int effect)
    {
        if (_pending.TryGetValue(rider, out var current)) {
            if (ReferenceEquals(current.Horse, horse)) {
                return;
            }

            Release(rider, current, true);
        }

        if (horse.HasRider) {
            var speech = locale.GetValue("pet.alreadymounted");
            horse.Chat(speech[Random.Shared.Next(speech.Length)]);
        }
        else if (rider.RidingHorse) {
            rider.GetClient()?.SendNotification("You are already riding a horse!");
        }
        else if (NextTo(rider, horse) && !horse.SetStep) {
            Mount(rider, horse, riderSequence, horseSequence, effect);
        }
        else {
            var pending = new PendingMount(horse, horse.Movement.LifetimeId, rider.Movement.LifetimeId, locale, effect);
            _pending[rider] = pending;
            rider.WalkingToHorse = horse;
            horse.AwaitsRider = true;
            navigation.StopWalk(horse);

            if (!horse.SetStep) {
                Approach(rider, pending);
            }
        }
    }

    // The horse turns to the rider, who gets on from the tile in front of it. With that tile blocked the rider walks onto the horse.
    private void Approach(RoomUser rider, PendingMount pending)
    {
        var horse = pending.Horse;

        if (NextTo(rider, horse)) {
            Mount(rider, pending);

            return;
        }

        navigation.ApplyDirty();
        horse.RotBody = horse.RotHead = Rotation.Calculate(horse.X, horse.Y, rider.X, rider.Y);
        horse.UpdateNeeded = true;
        var profile = context.Profiles.Refresh(rider);
        var occupancy = context.Occupancy(rider);
        var front = Neighbour(horse, horse.RotBody);
        var tile = Enumerable.Range(0, 8).Select(direction => Neighbour(horse, direction))
            .OrderByDescending(tile => tile == front)
            .ThenBy(tile => Math.Max(Math.Abs(tile.X - rider.X), Math.Abs(tile.Y - rider.Y)))
            .Where(tile => StandingSlots(tile.X, tile.Y).Any(slot => Unoccupied(profile, occupancy, slot)) && navigation.HasRoute(rider, tile.X, tile.Y))
            .Cast<(int X, int Y)?>()
            .FirstOrDefault();

        if (tile is not { } goal) {
            Release(rider, pending, true);

            return;
        }

        pending.Goal = goal;
        pending.StepsOntoHorse = goal != front;
        rider.MoveTo(goal.X, goal.Y);
    }

    private void Release(RoomUser rider, PendingMount pending, bool announce)
    {
        _pending.Remove(rider);
        rider.WalkingToHorse = null;
        pending.Horse.AwaitsRider = false;

        if (announce && Attached(pending.Horse, pending.HorseLifetime)) {
            ShowFigure(pending.Horse, false);
        }
    }

    private void Mount(RoomUser rider, PendingMount pending)
    {
        Release(rider, pending, false);
        Mount(rider, pending.Horse, rider.Movement.Commands.Read()?.Sequence ?? 0,
            pending.Horse.Movement.Commands.Read()?.Sequence ?? 0, pending.Effect);
    }

    private void Mount(RoomUser rider, RoomUser horse, long riderSequence, long horseSequence, int effect)
    {
        var supportZ = room.GetGameMap().SqAbsoluteHeight(horse.X, horse.Y);
        _sideSteps.Remove(rider);
        horse.Statusses.Clear();
        rider.RidingHorse = horse.RidingHorse = true;
        rider.HorseId = horse.VirtualId;
        horse.HorseId = rider.VirtualId;
        ShowFigure(horse, true);
        navigation.ForcePlaceThrough(horse, horse.X, horse.Y, supportZ, ForceResolution.Highest, horseSequence);
        var facing = horse.RotBody;
        navigation.ForcePlaceThrough(rider, horse.X, horse.Y, supportZ, ForceResolution.Highest, riderSequence);
        rider.RotHead = rider.RotBody = horse.RotHead = horse.RotBody = facing;
        rider.RidingEffect = effect;
        rider.ApplyEffect(effect);
        rider.UpdateNeeded = horse.UpdateNeeded = true;
    }

    private void RequestDismount(RoomUser rider, RoomUser horse, long riderSequence, long horseSequence, bool finishStep)
    {
        if (_pending.TryGetValue(rider, out var pending) && ReferenceEquals(pending.Horse, horse)) {
            Release(rider, pending, false);
            navigation.StopWalk(rider);

            return;
        }

        if (!Rides(rider, horse)) {
            rider.GetClient()?.SendNotification("Could not dismount this horse - You are not riding it!");

            return;
        }

        if (finishStep && navigation.StopAfterStep(rider)) {
            rider.Movement.ConsumedSequence = Math.Max(rider.Movement.ConsumedSequence, riderSequence);
            _dismounts[rider] = new(horse, horse.Movement.LifetimeId, rider.Movement.LifetimeId, riderSequence, horseSequence);

            return;
        }

        Dismount(rider, horse, riderSequence, horseSequence);
    }

    private void FinishDismounts()
    {
        foreach (var (rider, pending) in _dismounts.ToList()) {
            var riding = Present(rider, pending.RiderLifetime) && Attached(pending.Horse, pending.HorseLifetime) && Rides(rider, pending.Horse);

            if (riding && rider.Movement.StopAfterPending) {
                continue;
            }

            _dismounts.Remove(rider);

            if (riding) {
                Dismount(rider, pending.Horse, pending.RiderSequence, pending.HorseSequence);
            }
        }
    }

    private void Dismount(RoomUser rider, RoomUser horse, long riderSequence, long horseSequence)
    {
        _dismounts.Remove(rider);
        navigation.CancelThrough(rider, riderSequence);
        navigation.CancelThrough(horse, horseSequence);

        foreach (var status in new[] { "sit", "lay", "snf", "eat", "ded", "jmp" }) {
            horse.Statusses.Remove(status);
        }

        GetOff(rider, horse);
        context.RefreshMembership(horse);
        StepAside(rider, horse);
    }

    private void GetOff(RoomUser rider, RoomUser horse)
    {
        rider.RidingHorse = horse.RidingHorse = false;
        rider.HorseId = horse.HorseId = 0;
        rider.UpdateNeeded = horse.UpdateNeeded = true;
        rider.ApplyEffect(0);
        PostureService.Apply(room, navigation.Grid, rider);
        context.RefreshMembership(rider);
    }

    private void StepAside(RoomUser rider, RoomUser horse)
    {
        var state = rider.Movement;

        if ((state.Commands.Read()?.Sequence ?? 0) > state.ConsumedSequence) {
            return;
        }

        navigation.ApplyDirty();
        var rules = new MovementRules(navigation.Grid, navigation.Settings);
        var profile = context.Profiles.Refresh(rider);
        var occupancy = context.Occupancy(rider);
        var from = new NavPosition(rider.X, rider.Y, state.SupportZ);

        foreach (var turn in DismountTurns) {
            var direction = (horse.RotBody + turn) % 8;
            var (x, y) = Neighbour(horse, direction);

            if (!StandingSlots(x, y).Any(slot => rules.CanStep(profile, from, new(x, y, navigation.Grid.WalkZ[slot], slot),
                    StepPurpose.Goal, OccupancyView.InitialPlanning, occupancy).Ok)) {
                continue;
            }

            rider.MoveTo(x, y);
            _sideSteps[rider] = new(state.LifetimeId, x, y, (direction + 4) % 8);

            return;
        }
    }

    private void TurnToHorses()
    {
        foreach (var (rider, step) in _sideSteps.ToList()) {
            var present = Present(rider, step.RiderLifetime);

            if (present && rider.Movement.HasIntent && (rider.GoalX, rider.GoalY) == (step.X, step.Y)) {
                continue;
            }

            _sideSteps.Remove(rider);

            if (present && !rider.Movement.HasIntent && (rider.X, rider.Y) == (step.X, step.Y)) {
                rider.RotBody = rider.RotHead = step.Facing;
                rider.UpdateNeeded = true;
            }
        }
    }

    // A chair or a bed is no place to get on or off.
    private IEnumerable<int> StandingSlots(int x, int y)
    {
        var grid = navigation.Grid;

        if (!grid.InBounds(x, y)) {
            yield break;
        }

        var tile = grid.Tile(x, y);

        for (var ordinal = 0; ordinal < grid.SurfaceCount(tile); ordinal++) {
            var slot = grid.SurfaceAt(tile, ordinal);
            var flags = grid.Flags[slot];

            if ((flags & (NavFlags.Transit | NavFlags.Door)) != 0 && (flags & (NavFlags.GoalOnlySeat | NavFlags.GoalOnlyBed)) == 0) {
                yield return slot;
            }
        }
    }

    private bool Unoccupied(ActorProfile profile, PlanningOccupancy occupancy, int slot) => (occupancy.Targets[slot]
        & ClaimMatrix.BlockingMask(profile, navigation.Grid.Flags[slot], StepPurpose.Goal, OccupancyView.InitialPlanning)) == 0;

    private static (int X, int Y) Neighbour(RoomUser unit, int direction)
    {
        ReadOnlySpan<int> across = [0, 1, 1, 1, 0, -1, -1, -1];

        return (unit.X + across[direction], unit.Y - across[(direction + 2) % 8]);
    }

    private static bool NextTo(RoomUser rider, RoomUser horse)
        => Math.Abs(rider.X - horse.X) <= 1 && Math.Abs(rider.Y - horse.Y) <= 1;

    private static bool Rides(RoomUser rider, RoomUser horse) => rider.RidingHorse && rider.HorseId == horse.VirtualId && horse.HorseId == rider.VirtualId;

    private static bool Present(RoomUser rider, long lifetime) => rider.Movement.LifetimeId == lifetime && rider.Movement.State == NavState.Active;

    private bool Attached(RoomUser horse, long lifetime) => horse.Movement.LifetimeId == lifetime
        && horse.Movement.State == NavState.Active
        && ReferenceEquals(room.GetRoomUserManager().GetRoomUserByVirtualId(horse.VirtualId), horse);

    private void ShowFigure(RoomUser horse, bool riding)
        => room.SendPacket(new PetHorseFigureInformationComposer(PetAppearanceSnapshots.Horse(horse) with { Riding = riding }));
}
