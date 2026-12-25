using System.Drawing;
using Plus.HabboHotel.Rooms.PathFinding;

namespace Plus.HabboHotel.Items.Wired.Modern.Actions;

/// <summary>
/// The route of one furni to a furni or a user, tile by tile. Every tile is a new search from the tile before it.
/// The furni goes onto a target furni with its origin tile. It stops as soon as its footprint touches a user, or a furni it cannot stand on.
/// </summary>
public sealed class WiredMoveTowardsPath(Point target, bool targetIsUser, Size footprint, Size room, Func<Point, bool> placeable, Func<Point, double> height)
{
    private const int StepCost = 1000;
    private const int HighClimbCost = 900;
    // Up to here a furni climbs like a walking user.
    private const double WalkClimbToFurni = 1.05;
    // Between routes of equal length the one with fewer level diagonal steps wins, so this must stay below one CompareUnit in total.
    private const int DiagonalCost = 1;
    private const int CompareUnit = 100;

    private const int Unknown = -1;
    // A placement check reads the furni and users of a tile. It costs about this many tiles of the search itself.
    private const int CheckWork = 12;
    private const int FillWork = 256;

    private readonly bool _stopBeside = targetIsUser || !placeable(target);
    private int[]? _placeable, _heights;
    private Field[]? _fields;
    private Point? _unplaceableStart;

    /// <summary>How much this route has cost to work out, in tiles searched.</summary>
    public int Work { get; private set; }

    /// <summary>The tile the furni ends on after at most <paramref name="tiles"/> steps.</summary>
    public Point Walk(Point start, int tiles)
    {
        if (Arrived(start)) {
            return start;
        }

        if (!IsPlaceable(start)) {
            _unplaceableStart = start;
        }

        var at = start;

        for (var step = 0; step < tiles; step++) {
            var next = Next(at);

            if (next == at) {
                break;
            }

            if (_unplaceableStart != null) {
                _unplaceableStart = null;
                _fields = null;
            }

            at = next;
        }

        return at;
    }

    private Point Next(Point start)
    {
        if (Arrived(start)) {
            return start;
        }

        var distance = Distance(start);

        if (distance == 1 && Connected(start, target)) {
            return target;
        }

        var toward = new Point(start.X + Math.Sign(target.X - start.X), start.Y + Math.Sign(target.Y - start.Y));
        var canStepToward = Passable(toward) && Connected(start, toward);

        if (distance == 2 && canStepToward) {
            return toward;
        }

        // Straight in line, the step straight ahead wins when it is on one of the shortest routes, unless it drops or climbs high.
        var inLine = _stopBeside && canStepToward && (start.X == target.X || start.Y == target.Y) && Rise(start, toward) is > -StepClimb.Low and <= StepClimb.Full;
        _fields ??= Goals(start);
        int? best = null;
        var next = start;
        var straightAhead = false;
        List<Field> cutOff = [];

        // Of the equally short routes the one to the tile nearest to the furni wins.
        foreach (var field in _fields.OrderBy(field => PathTieBreak.Heuristic(start.X, start.Y, field.First.X, field.First.Y))) {
            if (cutOff.Any(area => area.SettledCost(field.First) != null)) {
                continue;
            }

            // An equally short route matters only for the step straight ahead.
            if (field.CostTo(start, best is { } limit ? (inLine ? limit + 1 : limit) * CompareUnit - 1 : int.MaxValue) is not { } cost) {
                if (field.Exhausted) {
                    cutOff.Add(field);
                }

                continue;
            }

            var length = cost / CompareUnit;
            var better = best == null || length < best;

            if (better) {
                (best, straightAhead) = (length, false);
                next = FirstStep(field, start, toward, cost);
            }

            straightAhead |= inLine && field.SettledCost(toward) is { } rest && (rest + Cost(start, toward)) / CompareUnit <= best;
        }

        return straightAhead ? toward : next;
    }

    private Point FirstStep(Field field, Point start, Point toward, int cost)
    {
        Point? first = null;

        foreach (var (x, y) in PathTieBreak.Neighbours) {
            var tile = new Point(start.X + x, start.Y + y);

            if (field.SettledCost(tile) is not { } rest || !Connected(start, tile) || rest + Cost(start, tile) != cost) {
                continue;
            }

            if (tile == toward && !StepClimb.LosesPriority(Rise(start, tile))) {
                return tile;
            }

            first ??= tile;
        }

        return first ?? start;
    }

    /// <summary>One search per tile next to the target, in neighbour order. One search in total to a furni.</summary>
    private Field[] Goals(Point mover)
    {
        if (_stopBeside) {
            return [.. from x in Enumerable.Range(target.X - footprint.Width, footprint.Width + 2)
                from y in Enumerable.Range(target.Y - footprint.Height, footprint.Height + 2)
                let tile = new Point(x, y)
                where Distance(tile) == 1 && Passable(tile)
                select new Field(this, mover, [(tile, 0)])];
        }

        List<(Point, int)> last = [];

        foreach (var (x, y) in PathTieBreak.Neighbours) {
            var tile = new Point(target.X + x, target.Y + y);

            if (Passable(tile) && Connected(tile, target)) {
                last.Add((tile, x == 0 || y == 0 ? 0 : DiagonalCost + (HeightOf(target) > HeightOf(tile) ? StepCost : 0)));
            }
        }

        return last.Count == 0 ? [] : [new(this, mover, last)];
    }

    private bool Arrived(Point tile) => Distance(tile) is var distance && (distance == 0 || _stopBeside && distance == 1);

    private int Distance(Point tile) => _stopBeside
        ? Math.Max(Math.Max(tile.X - target.X, target.X - (tile.X + footprint.Width - 1)), Math.Max(tile.Y - target.Y, target.Y - (tile.Y + footprint.Height - 1)))
        : PathTieBreak.Heuristic(tile.X, tile.Y, target.X, target.Y);

    private int Cost(Point from, Point to)
    {
        var diagonal = from.X != to.X && from.Y != to.Y;
        var rise = Rise(from, to);

        if (_stopBeside ? rise <= StepClimb.Low : rise <= WalkClimbToFurni) {
            // Towards a user a diagonal drop costs no more than a straight step.
            return StepCost + (_stopBeside && rise <= -StepClimb.Low ? 0 : StepClimb.Cost(rise, diagonal, StepCost, DiagonalCost));
        }

        if (rise <= StepClimb.Full) {
            return StepCost + (diagonal ? StepCost + DiagonalCost : 2 * DiagonalCost);
        }

        // Up to about two high every high climb costs the same. A diagonal one costs one step more; to a tile beside the target only when both tiles beside it are free and lower.
        var cost = StepCost + Math.Max(HighClimbCost, (int)Math.Round(rise * 550) - 100);

        return diagonal && (!_stopBeside || Lower(new(from.X, to.Y)) && Lower(new(to.X, from.Y))) ? cost + StepCost : cost;

        bool Lower(Point beside) => Passable(beside) && HeightOf(beside) < HeightOf(to);
    }

    private bool Connected(Point from, Point to) => from.X == to.X || from.Y == to.Y || Passable(new(from.X, to.Y)) || Passable(new(to.X, from.Y));

    private bool Passable(Point tile) => tile == _unplaceableStart || (_stopBeside ? Distance(tile) > 0 : tile != target) && IsPlaceable(tile);

    private bool IsPlaceable(Point tile)
    {
        if (IndexOf(tile) is not (>= 0 and var index)) {
            return false;
        }

        _placeable ??= Unset();

        if (_placeable[index] == Unknown) {
            _placeable[index] = placeable(tile) ? 1 : 0;
            Work += CheckWork;
        }

        return _placeable[index] == 1;
    }

    private double Rise(Point from, Point to) => (HeightOf(to) - HeightOf(from)) / 1000d;

    // In thousandths, so equal heights compare equal.
    private int HeightOf(Point tile)
    {
        var index = IndexOf(tile);
        _heights ??= Unset();

        if (_heights[index] == Unknown) {
            _heights[index] = Math.Max((int)Math.Round(height(tile) * 1000), 0);
        }

        return _heights[index];
    }

    private int IndexOf(Point tile) => (uint)tile.X < (uint)room.Width && (uint)tile.Y < (uint)room.Height ? tile.Y * room.Width + tile.X : -1;

    private int[] Unset()
    {
        var tiles = new int[room.Width * room.Height];
        Array.Fill(tiles, Unknown);
        Work += tiles.Length / FillWork;

        return tiles;
    }

    /// <summary>
    /// The cost from a tile to one goal. The search heads for the furni, and it also works out every tile that is on one of the best routes.
    /// </summary>
    private sealed class Field
    {
        private readonly WiredMoveTowardsPath _path;
        private readonly int[] _settled;
        private readonly PriorityQueue<(Point Tile, int Cost), int> _open = new();
        private readonly Point _mover;

        public Field(WiredMoveTowardsPath path, Point mover, IReadOnlyList<(Point Tile, int Cost)> goals)
        {
            _path = path;
            _mover = mover;
            _settled = path.Unset();
            First = goals[0].Tile;

            foreach (var (tile, cost) in goals) {
                _open.Enqueue((tile, cost), cost + Ahead(tile));
            }
        }

        public Point First { get; }
        public bool Exhausted => _open.Count == 0;

        public int? SettledCost(Point tile) => _path.IndexOf(tile) is >= 0 and var index && _settled[index] is not Unknown and var cost ? cost : null;

        public int? CostTo(Point tile, int limit)
        {
            var ahead = Ahead(tile);

            while (_open.TryPeek(out var current, out var key)) {
                // Costs in the same unit compare as equal, so all of them are worked out.
                if (key - ahead > (SettledCost(tile) is { } known ? known / CompareUnit * CompareUnit + CompareUnit - 1 : limit)) {
                    break;
                }

                _open.Dequeue();

                if (SettledCost(current.Tile) != null) {
                    continue;
                }

                _settled[_path.IndexOf(current.Tile)] = current.Cost;
                _path.Work++;

                foreach (var (x, y) in PathTieBreak.Neighbours) {
                    var from = new Point(current.Tile.X + x, current.Tile.Y + y);

                    if (SettledCost(from) == null && _path.Passable(from) && _path.Connected(from, current.Tile)) {
                        var cost = current.Cost + _path.Cost(from, current.Tile);
                        _open.Enqueue((from, cost), cost + Ahead(from));
                    }
                }
            }

            return SettledCost(tile) is { } found && found <= limit ? found : null;
        }

        // No step costs less than this.
        private int Ahead(Point tile) => StepCost * PathTieBreak.Heuristic(tile.X, tile.Y, _mover.X, _mover.Y);
    }
}
