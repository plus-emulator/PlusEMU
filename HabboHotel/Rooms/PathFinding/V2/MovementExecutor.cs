using System.Buffers;

namespace Plus.HabboHotel.Rooms.PathFinding;

internal sealed class MovementExecutor(Room room, MovementContext context, RebindService rebind,
    CommitService commit, CommandIntake intake, MovementSearch search, AnnounceService announce,
    ActorTickService ticks) : IMovementEngine
{
    private const int StackActorLimit = 512;

    public void Tick()
    {
        announce.EndJumps();
        var snapshot = room.GetRoomUserManager().GetUserList();
        var buffer = ArrayPool<RoomUser>.Shared.Rent(snapshot.Count);
        bool[]? rented = null;

        try {
            snapshot.CopyTo(buffer, 0);
            var actors = buffer.AsSpan(0, snapshot.Count);
            actors.Sort(static (left, right) => left.VirtualId.CompareTo(right.VirtualId));
            Span<bool> committed = actors.Length <= StackActorLimit
                ? stackalloc bool[actors.Length]
                : rented = ArrayPool<bool>.Shared.Rent(actors.Length);
            TickActors(actors, committed);
        }
        finally {
            ArrayPool<RoomUser>.Shared.Return(buffer, clearArray: true);

            if (rented != null) {
                ArrayPool<bool>.Shared.Return(rented);
            }
        }
    }

    private void TickActors(ReadOnlySpan<RoomUser> actors, Span<bool> committed)
    {
        // Both phases use the same snapshot, even when a landing changes room membership.
        for (var i = 0; i < actors.Length; i++) {
            committed[i] = PhaseA(actors[i]);
        }

        if (room.MDisposed) {
            return;
        }

        search.Run();

        for (var i = 0; i < actors.Length; i++) {
            PhaseC(actors[i], committed[i]);
        }

        context.Claims.ReleaseRollers();

        if (!room.MDisposed) {
            ticks.EndCycle();
        }
    }

    private bool PhaseA(RoomUser actor)
    {
        var state = actor.Movement;

        if (state.State != NavState.Active) {
            return false;
        }

        state.TickLocationRevision = state.LocationRevision;
        rebind.Rebind(actor);
        context.RefreshMembership(actor);

        if (!ticks.BeforeMovement(actor)) {
            return false;
        }

        var committed = commit.Commit(actor);

        if (Eligible(actor)) {
            intake.Consume(actor);
        }

        return committed;
    }

    private void PhaseC(RoomUser actor, bool committed)
    {
        if (!Eligible(actor)) {
            return;
        }

        announce.Announce(actor, committed);

        if (!Eligible(actor)) {
            return;
        }

        announce.SynchronizeHorse(actor);

        if (Eligible(actor)) {
            ticks.AfterMovement(actor);
        }
    }
    private static bool Eligible(RoomUser actor) => actor.Movement.State == NavState.Active
        && actor.Movement.TickLocationRevision == actor.Movement.LocationRevision;
}
