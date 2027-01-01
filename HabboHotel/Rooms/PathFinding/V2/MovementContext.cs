namespace Plus.HabboHotel.Rooms.PathFinding;

internal sealed class MovementContext(Room room, RoomNavigation navigation, LandingEffects landingEffects, FloorEffectService floorEffects, MovementProfileService profiles)
{
    internal Room Room { get; } = room;
    internal RoomNavigation Navigation { get; } = navigation;
    internal NavGrid Grid => Navigation.Grid;
    internal RouteGraph Graph { get; } = new(navigation.Grid);
    internal PlanningGridCache PlanningGrids { get; } = new(navigation.Grid);
    internal GuildGateExecution GuildGates { get; } = new(room, navigation.Grid);
    internal LandingEffects LandingEffects { get; } = landingEffects;
    internal FloorEffectService FloorEffects { get; } = floorEffects;
    internal MovementProfileService Profiles { get; } = profiles;
    internal TransportLandingService TransportLandings { get; } = new(room);
    internal GeometryPublicationService Geometry { get; set; } = null!;
    internal ClaimLedger Claims { get; } = new(navigation.Grid);
    internal SearchScheduler<RoomUser> Scheduler { get; } = new();
    internal ApproachIntentRegistry Approaches { get; } = new();
    internal ApproachGoalResolver ApproachGoals => _approachGoals ??= new(this);
    private ApproachGoalResolver? _approachGoals;
    private PlanningOccupancy _executionOccupancy = new(navigation.Grid.SlotCapacity);
    private readonly Route _probe = new();
    private readonly PathSearch _probeSearch = new(navigation.Grid, navigation.Settings);

    internal void RefreshMembership(RoomUser actor)
    {
        var grid = Navigation.Grid;

        if (!grid.InBounds(actor.X, actor.Y)) {
            Claims.Remove(actor);

            return;
        }

        var tile = grid.Tile(actor.X, actor.Y);
        Claims.EnsureCapacity(grid.SlotCapacity);
        Claims.Move(actor, MembershipSlot(actor.Movement.CurrentRef), tile, IsWalking(actor),
            Group(actor));
    }
    // K=1 keeps the tile slot; a layered reference without a live surface is off-graph.
    private int? MembershipSlot(SurfaceRef? current)
    {
        if (current is not { } surface) {
            return null;
        }

        if (!Grid.Layered) {
            return surface.Tile;
        }

        var slot = Grid.SlotOf(surface);

        return slot >= 0 && Grid.Active(slot) ? slot : null;
    }
    private bool IsWalking(RoomUser actor)
    {
        if (actor.IsBot && actor.RidingHorse) {
            var rider = Room.GetRoomUserManager().GetRoomUserByVirtualId(actor.HorseId);

            if (rider is { RidingHorse: true }) {
                return rider.Movement.HasIntent;
            }
        }

        return actor.Movement.HasIntent;
    }
    internal long Group(RoomUser actor)
    {
        if (actor.RidingHorse && actor.IsBot) {
            foreach (var rider in Room.GetRoomUserManager().GetUserList()) {
                if (!rider.IsBot && rider.RidingHorse && rider.HorseId == actor.VirtualId) {
                    return rider.Movement.LifetimeId;
                }
            }
        }

        return actor.Movement.LifetimeId;
    }
    internal void Replan(RoomUser actor)
    {
        var state = actor.Movement;

        if (state.HasIntent) {
            Scheduler.Enqueue(actor, state.LifetimeId, state.GoalRevision);
        }
    }
    // Uses the goal and occupancy a click uses. A search its budget cuts short counts as a route.
    internal bool HasRoute(RoomUser actor, int x, int y)
    {
        var grid = Grid;
        var profile = Profiles.Refresh(actor);
        var start = new NavPosition(actor.X, actor.Y, actor.Movement.SupportZ);
        var goal = ResolveClick(actor, profile, start, x, y);
        using var lease = PathWorkspacePool.Rent(grid.SlotCapacity,
            profile.LegacyOverride ? grid.SlotCapacity : grid.ActiveNodeCount);

        return _probeSearch.Find(new(profile, start, x, y, Goals: goal,
                View: OccupancyView.InitialPlanning), lease.Workspace, _probe)
            is not (PathOutcome.InvalidGoal or PathOutcome.Unreachable);
    }

    internal AcceptedGoal ResolveClick(RoomUser actor, ActorProfile profile, in NavPosition start, int x, int y)
    {
        Claims.EnsureCapacity(Grid.SlotCapacity);

        return GoalResolver.ResolveLiveClick(Grid, profile, start, x, y, Claims, Group(actor));
    }

    internal PlanningOccupancy Occupancy(RoomUser actor)
    {
        Claims.EnsureCapacity(Grid.SlotCapacity);

        return Claims.Snapshot(Group(actor));
    }
    // Furniture stays frozen for the command; avatar occupancy is refreshed for each repair.
    // Stable surfaces, not mutable slot numbers, carry occupancy between the two grid versions.
    internal PlanningOccupancy Occupancy(RoomUser actor, NavGrid planningGrid)
    {
        if (!planningGrid.Layered) {
            return Occupancy(actor);
        }

        Claims.EnsureCapacity(Grid.SlotCapacity);
        var result = new PlanningOccupancy(planningGrid.SlotCapacity);
        var group = Group(actor);

        for (var slot = 0; slot < planningGrid.SlotCapacity; slot++) {
            if (!planningGrid.Active(slot)) {
                continue;
            }

            var reference = planningGrid.Reference(slot);
            var liveSlot = Grid.SlotOf(reference);

            if (liveSlot < 0 || !Grid.Active(liveSlot)) {
                liveSlot = SurfaceSelection.Select(Grid, reference.Tile, planningGrid.WalkZ[slot], ForceResolution.ExactZ);
            }

            result.Targets[slot] = liveSlot >= 0 ? Claims.OccupancyAt(liveSlot, group)
                : Claims.OccupancyAt(reference.Tile, group) & TargetOccupancy.OffGraph;
        }

        return result;
    }
    internal PlanningOccupancy OccupancyAt(RoomUser actor, int slot, IReadOnlySet<RoomUser>? departing = null)
    {
        Claims.EnsureCapacity(Grid.SlotCapacity);

        if (_executionOccupancy.Targets.Length < Grid.SlotCapacity) {
            _executionOccupancy = new(Grid.SlotCapacity);
        }

        _executionOccupancy.Targets[slot] = Claims.OccupancyAt(slot, Group(actor), departing);

        return _executionOccupancy;
    }
}
