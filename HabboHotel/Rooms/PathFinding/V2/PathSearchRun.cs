using System.Runtime.CompilerServices;

namespace Plus.HabboHotel.Rooms.PathFinding;

// One warmed search over a workspace. A struct so the hot path stays allocation-free.
// It searches from the goal back to the start, so the walk can choose between equally good steps from every tile.
internal readonly struct PathSearchRun
{
    // Between routes of equal length the one with fewer diagonal steps wins.
    private const int StepWeight = 4096;
    private const int DiagonalCost = 2;

    private readonly NavGrid _grid;
    private readonly MovementRules _rules;
    private readonly PathfindingSettings _settings;
    private readonly SearchRequest _req;
    private readonly PathWorkspace _ws;
    private readonly bool _legacy, _diagonal;
    private readonly int _address, _nodes, _generation, _closed;
    private readonly int[] _stamps, _costs, _parents, _sequences;
    private readonly NavFlags[] _flags;
    private readonly double[] _heights;

    private readonly AcceptedGoal _goal;

    public PathSearchRun(NavGrid grid, MovementRules rules, PathfindingSettings settings, in SearchRequest req, PathWorkspace ws,
        in AcceptedGoal goal)
    {
        _grid = grid;
        _rules = rules;
        _settings = settings;
        _req = req;
        _ws = ws;
        _goal = goal;
        _legacy = req.Actor.LegacyOverride;
        _diagonal = req.Actor.DiagonalEnabled;
        _stamps = ws.Stamp;
        _costs = ws.G;
        _parents = ws.Parent;
        _sequences = ws.Sequence;
        _generation = ws.Generation;
        _closed = -_generation;
        _flags = grid.Flags;
        _heights = _legacy ? grid.LegacyZ : grid.WalkZ;
        _address = _legacy ? grid.TileCount : grid.SlotCapacity;
        _nodes = _legacy ? _address : grid.ActiveNodeCount;
    }

    public PathOutcome Execute(int startSlot, Route into)
    {
        var start = startSlot < 0 ? _address : startSlot;
        Seed(start);
        var cap = _req.Complete ? _nodes + 1 : _settings.MaxExpansionsPerSearch ?? _nodes + 1;

        while (_ws.Count > 0) {
            var current = _ws.Pop();

            if (current == start) {
                Reconstruct(start, into);

                return PathOutcome.Found;
            }

            if (_ws.Expansions >= cap) {
                return PathOutcome.BudgetCancelled;
            }

            _ws.Expansions++;
            _stamps[current] = _closed;
            ExpandNeighbours(current, start);
        }

        return PathOutcome.Unreachable;
    }

    // The highest surface of the goal comes last. The others cost half a step, so they only win when they are fewer steps away.
    private void Seed(int start)
    {
        for (var index = 0; index < _goal.Count; index++) {
            var slot = _goal[index];
            _stamps[slot] = _generation;
            _costs[slot] = index == _goal.Count - 1 ? 0 : ClaimMatrix.Step * StepWeight / 2;
            _sequences[slot] = _ws.NextSequence++;
            _ws.Insert(slot, Key(slot, start, _goal.X, _goal.Y));
        }
    }

    private void ExpandNeighbours(int current, int start)
    {
        var to = _grid.Position(current, _legacy);

        foreach (var (dx, dy) in PathTieBreak.Neighbours) {
            if (!_diagonal && dx != 0 && dy != 0) {
                continue;
            }

            var x = to.X + dx;
            var y = to.Y + dy;

            if ((uint)x >= _grid.Width || (uint)y >= _grid.Height) {
                continue;
            }

            if (x == _req.Start.X && y == _req.Start.Y) {
                Relax(start, _req.Start, current, to, start);
            }

            var tile = y * _grid.Width + x;
            var surfaces = _legacy ? 1 : _grid.SurfaceCount(tile);

            for (var ordinal = 0; ordinal < surfaces; ordinal++) {
                var slot = _legacy ? tile : _grid.SurfaceAt(tile, ordinal);

                if (slot != start && (_legacy || (_flags[slot] & ~NavFlags.FloorLocked) != 0)) {
                    Relax(slot, new(x, y, _heights[slot], slot), current, to, start);
                }
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Relax(int previous, in NavPosition from, int current, in NavPosition to, int start)
    {
        var stamp = _stamps[previous];

        if (stamp == _closed) {
            return;
        }

        var seen = stamp == _generation;
        var cost = _costs[current] + StepCost(from, to, current);

        if (seen && cost >= _costs[previous] || !Allows(from, to, current)) {
            return;
        }

        _costs[previous] = cost;

        if (!seen) {
            _stamps[previous] = _generation;
            _sequences[previous] = _ws.NextSequence++;
        }

        var key = Key(previous, start, from.X, from.Y);

        if (seen) {
            _ws.Decrease(previous, key);
        }
        else {
            _ws.Insert(previous, key);
        }
    }

    private StepPurpose PurposeOf(int slot) => _goal.Contains(slot) ? StepPurpose.Goal : StepPurpose.Transit;

    private int StepCost(in NavPosition from, in NavPosition to, int slot)
    {
        var diagonal = to.X != from.X && to.Y != from.Y;

        return ClaimMatrix.StepCost(_req.Actor, PurposeOf(slot), _req.View, _req.Occupancy?.Targets[slot] ?? TargetOccupancy.None, diagonal) * StepWeight
            + StepClimb.Cost(_req.Actor.IgnoreStepHeight || _legacy ? 0 : to.Z - from.Z, diagonal, ClaimMatrix.Step * StepWeight, DiagonalCost)
            + (to.Z < from.Z && DropsPastSurface(from, to) ? ClaimMatrix.Step * StepWeight : 0);
    }

    // Such a drop costs more than any climb, so a walk over raised furni does not fall to the floor below it.
    private bool DropsPastSurface(in NavPosition from, in NavPosition to)
    {
        var tile = to.Y * _grid.Width + to.X;
        var surfaces = _legacy ? 1 : _grid.SurfaceCount(tile);

        for (var ordinal = 1; ordinal < surfaces; ordinal++) {
            var slot = _grid.SurfaceAt(tile, ordinal);
            var other = _grid.Position(slot, _legacy);

            if (other.Z > to.Z && Math.Abs(other.Z - from.Z) <= from.Z - to.Z && Allows(from, other, slot)) {
                return true;
            }
        }

        return false;
    }

    private bool Allows(in NavPosition from, in NavPosition to, int slot)
    {
        if (_req.Exclusions != null && !_req.Exclusions.Allows(from, Reference(slot))) {
            return false;
        }

        _ws.CanStepCalls++;

        return _rules.CanStepKnownNeighbour(_req.Actor, from, to, slot, PurposeOf(slot), _req.View, _req.Occupancy).Ok;
    }

    private SurfaceRef Reference(int slot) => _legacy ? new(slot, 0, SurfaceKind.Floor) : _grid.Reference(slot);

    // The start comes last among equal keys, so every tile of every best route is settled before it.
    private UInt128 Key(int slot, int start, int x, int y)
    {
        var dx = Math.Abs(x - _req.Start.X);
        var dy = Math.Abs(y - _req.Start.Y);
        var ahead = ClaimMatrix.Step * StepWeight * Math.Max(dx, dy) + (_diagonal ? DiagonalCost * Math.Min(dx, dy) : 0);
        var total = (long)_costs[slot] + ahead;

        return slot == start ? PathTieBreak.LastKey(total)
            : PathTieBreak.Key(total, x, y, _req.Start.X, _req.Start.Y, _legacy ? (byte)0 : _grid.Ordinal[slot], _sequences[slot]);
    }

    private void Reconstruct(int start, Route into)
    {
        var count = 0;
        var at = start;

        for (var from = _req.Start; at == start || !_goal.Contains(at); count++) {
            var next = Next(at, from);
            _parents[at] = next;
            at = next;
            from = _grid.Position(next, _legacy);
        }

        into.EnsureCapacity(count);
        into.Count = count;
        into.GridVersion = _grid.Version;
        at = start;

        for (var index = 0; index < count; index++) {
            at = _parents[at];
            into.Set(index, Reference(at));
        }

        into.GoalSurface = Reference(at);
    }

    // Among the equally good steps the one straight at the goal wins, unless its climb is a low one. Then the first in neighbour order wins.
    private int Next(int at, in NavPosition from)
    {
        var towardX = Math.Sign(_goal.X - from.X);
        var towardY = Math.Sign(_goal.Y - from.Y);
        var straight = Best(at, from, towardX, towardY);

        if (straight >= 0 && !StepClimb.LosesPriority(_grid.Position(straight, _legacy).Z - from.Z)) {
            return straight;
        }

        foreach (var (dx, dy) in PathTieBreak.Neighbours) {
            var next = Best(at, from, dx, dy);

            if (next >= 0) {
                return next;
            }
        }

        throw new InvalidOperationException("A settled tile has no next step.");
    }

    private int Best(int at, in NavPosition from, int dx, int dy)
    {
        var x = from.X + dx;
        var y = from.Y + dy;

        if (dx == 0 && dy == 0 || !_diagonal && dx != 0 && dy != 0 || (uint)x >= _grid.Width || (uint)y >= _grid.Height) {
            return -1;
        }

        var tile = y * _grid.Width + x;
        var surfaces = _legacy ? 1 : _grid.SurfaceCount(tile);

        for (var ordinal = 0; ordinal < surfaces; ordinal++) {
            var slot = _legacy ? tile : _grid.SurfaceAt(tile, ordinal);

            if (_stamps[slot] != _closed) {
                continue;
            }

            var to = _grid.Position(slot, _legacy);

            if (_costs[slot] + StepCost(from, to, slot) == _costs[at] && Allows(from, to, slot)) {
                return slot;
            }
        }

        return -1;
    }
}
