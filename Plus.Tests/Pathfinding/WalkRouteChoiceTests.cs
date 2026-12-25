using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.PathFinding;
using Xunit;

namespace Plus.Tests.Pathfinding;

public class WalkRouteChoiceTests
{
    private const int Size = 14;

    // Between routes of equal length the one with the fewest diagonal steps wins.
    [Theory]
    [InlineData(5, 9, 7, 4, "5,8 5,7 5,6 6,5 7,4")]
    [InlineData(10, 4, 9, 12, "9,5 9,6 9,7 8,8 9,9 9,10 9,11 9,12")]
    [InlineData(4, 13, 11, 9, "5,12 6,11 7,11 8,11 9,10 10,10 11,9")]
    [InlineData(5, 12, 11, 10, "6,11 7,11 8,11 9,10 10,10 11,10")]
    public void AWalkAroundFurniTakesTheFewestDiagonalSteps(int x, int y, int goalX, int goalY, string expected)
    {
        (int X, int Y)[] furni = [(9, 8), (10, 9), (6, 6), (7, 6), (8, 10)];

        Assert.Equal(expected, Walk(x, y, goalX, goalY, [], furni));
    }

    [Theory]
    [InlineData(0.15, 4, 9, 10, 9, "5,9 6,9 7,9 8,9 9,9 10,9")]
    [InlineData(0.4, 4, 9, 10, 9, "5,9 6,9 7,9 8,9 9,9 10,9")]
    [InlineData(0.5, 4, 9, 10, 9, "5,9 6,9 7,8 8,9 9,9 10,9")]
    [InlineData(0.8, 10, 9, 4, 9, "9,9 8,9 7,8 6,9 5,9 4,9")]
    [InlineData(0.3, 5, 7, 9, 11, "6,8 7,9 8,10 9,11")]
    [InlineData(0.5, 5, 7, 9, 11, "6,8 6,9 7,10 8,11 9,11")]
    [InlineData(0.8, 9, 11, 5, 7, "8,10 7,9 6,8 5,7")]
    [InlineData(1.0, 9, 11, 5, 7, "8,10 7,10 6,9 5,8 5,7")]
    [InlineData(1.0, 5, 7, 9, 11, "6,8 6,9 7,10 8,11 9,11")]
    public void AWalkGoesAroundAHigherFurniAlone(double height, int x, int y, int goalX, int goalY, string expected)
        => Assert.Equal(expected, Walk(x, y, goalX, goalY, new() { [(7, 9)] = height }, []));

    // The way up to a wide raised floor has no shorter way around.
    [Theory]
    [InlineData(5, 6, 10, 11, "6,7 7,8 8,9 9,10 10,11")]
    [InlineData(10, 11, 5, 6, "9,10 8,9 7,8 6,7 5,6")]
    [InlineData(6, 11, 10, 7, "7,10 8,9 9,8 10,7")]
    [InlineData(4, 8, 11, 8, "5,8 6,8 7,8 8,8 9,8 10,8 11,8")]
    public void AWalkOntoARaisedFloorStaysOnTheShortestRoute(int x, int y, int goalX, int goalY, string expected)
    {
        var terrace = Enumerable.Range(8, 4).SelectMany(column => Enumerable.Range(6, 6).Select(row => (column, row))).ToDictionary(tile => tile, _ => 1.0);

        Assert.Equal(expected, Walk(x, y, goalX, goalY, terrace, []));
    }

    private static string Walk(int x, int y, int goalX, int goalY, Dictionary<(int X, int Y), double> heights, (int X, int Y)[] blocked)
    {
        var z = new double[Size * Size];
        var states = new SquareState[Size * Size];

        foreach (var ((tileX, tileY), height) in heights) {
            z[tileY * Size + tileX] = height;
        }

        for (var tile = 0; tile < states.Length; tile++) {
            var position = (X: tile % Size, Y: tile / Size);
            states[tile] = position.X is < 4 or > 11 || position.Y < 1 ? SquareState.Blocked : SquareState.Open;
        }

        var (grid, inputs, compiler) = NavTest.Create(Size, Size, z: z, states: states);
        uint id = 1;

        foreach (var (tileX, tileY) in blocked) {
            inputs.Publish(NavTest.Record(id, id++, [tileY * Size + tileX], h: 1, walkable: false));
        }

        compiler.ApplyNow();
        var route = new Route();
        using var lease = PathWorkspacePool.Rent(grid.SlotCapacity, grid.ActiveNodeCount);
        var outcome = new PathSearch(grid, new()).Find(new(new(), grid.Position(grid.Tile(x, y)), goalX, goalY), lease.Workspace, route);
        Assert.Equal(PathOutcome.Found, outcome);

        return string.Join(' ', route.Steps.ToArray().Select(step => $"{step.Tile % Size},{step.Tile / Size}"));
    }
}
