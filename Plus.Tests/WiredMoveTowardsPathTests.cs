using System.Drawing;
using System.Text.Json;
using Plus.HabboHotel.Items.Wired.Modern.Actions;
using Xunit;

namespace Plus.Tests;

public class WiredMoveTowardsPathTests
{
    private sealed record Field(bool Furni, int Width, int Length, int[] Target, double[][] Heights, int[][] Blocked, int[][] Paths);

    [Fact]
    public void AFurniTakesTheSameTilesAsOnHabbo()
    {
        var fields = JsonSerializer.Deserialize<Field[]>(File.ReadAllText(HabbiconPacketTests.Repo("Plus.Tests/Fixtures/MoveFurniTowardsPaths.json")),
            JsonSerializerOptions.Web)!;
        var wrong = new List<string>();

        foreach (var field in fields) {
            var target = new Point(field.Target[0], field.Target[1]);
            var heights = field.Heights.ToDictionary(row => new Point((int)row[0], (int)row[1]), row => row[2]);
            var blocked = field.Blocked.Select(row => new Point(row[0], row[1])).ToHashSet();

            foreach (var path in field.Paths) {
                var end = Path(target, !field.Furni, new(field.Width, field.Length), heights, blocked).Walk(new(path[0], path[1]), path[2]);

                if (end != new Point(path[3], path[4])) {
                    wrong.Add($"{path[0]},{path[1]} to {target}: {end} instead of {path[3]},{path[4]}");
                }
            }
        }

        Assert.Empty(wrong);
    }

    [Theory]
    [InlineData(5, 7, 1)]
    [InlineData(6, 7, 2)]
    [InlineData(7, 6, 3)]
    [InlineData(7, 5, 4)]
    [InlineData(8, 4, 5)]
    [InlineData(8, 4, 100)]
    public void AFurniStopsNextToATargetItCannotStandOn(int x, int y, int tiles) =>
        Assert.Equal(new Point(x, y), Path(new(8, 3), false, new(1, 1), new() { [new(8, 3)] = 1 }, [new(8, 3), new(6, 6), new(5, 5)]).Walk(new(4, 8), tiles));

    [Theory]
    [InlineData(false, 1, 6, 5)]
    [InlineData(true, 1, 4, 5)]
    [InlineData(true, 2, 5, 4)]
    [InlineData(true, 100, 6, 5)]
    public void ADiagonalStepNeedsOneFreeTileBesideIt(bool bothBlocked, int tiles, int x, int y) =>
        Assert.Equal(new Point(x, y), Path(new(6, 5), false, new(1, 1), new() { [new(6, 5)] = 1 }, bothBlocked ? [new(6, 6), new(5, 5)] : [new(6, 6)])
            .Walk(new(5, 6), tiles));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NoRouteMeansNoMove(bool user)
    {
        HashSet<Point> wall = [.. Enumerable.Range(4, 8).Select(x => new Point(x, 9))];

        Assert.Equal(new Point(6, 12), Path(new(6, 5), user, new(1, 1), [], wall).Walk(new(6, 12), 100));
    }

    [Fact]
    public void AFurniLeavesATileItCouldNotBePlacedOnAndDoesNotWalkBackOverIt()
    {
        Assert.Equal(new Point(8, 11), Path(new(8, 5), true, new(1, 1), [], [new(8, 12)]).Walk(new(8, 12), 1));
        Assert.Equal(new Point(8, 6), Path(new(8, 5), true, new(1, 1), [], [new(8, 12)]).Walk(new(8, 12), 100));
    }

    [Theory]
    [InlineData(0.15, false, 4, 9, 10, 9, "5,9 6,9 7,9 8,9 9,9 10,9")]
    [InlineData(0.15, false, 5, 7, 9, 11, "6,8 7,9 8,10 9,11")]
    [InlineData(0.15, false, 9, 11, 5, 7, "8,10 7,9 6,8 5,7")]
    [InlineData(0.4, false, 4, 9, 10, 9, "5,9 6,9 7,9 8,9 9,9 10,9")]
    [InlineData(0.4, false, 5, 7, 9, 11, "6,8 7,9 8,10 9,11")]
    [InlineData(0.4, false, 9, 11, 5, 7, "8,10 7,9 6,8 5,7")]
    [InlineData(0.5, false, 4, 9, 10, 9, "5,9 6,9 7,8 8,9 9,9 10,9")]
    [InlineData(0.5, false, 5, 7, 9, 11, "6,8 6,9 7,10 8,11 9,11")]
    [InlineData(0.5, false, 9, 11, 5, 7, "8,10 7,9 6,8 5,7")]
    [InlineData(0.8, false, 4, 9, 10, 9, "5,9 6,9 7,8 8,9 9,9 10,9")]
    [InlineData(0.8, false, 5, 7, 9, 11, "6,8 6,9 7,10 8,11 9,11")]
    [InlineData(0.8, false, 9, 11, 5, 7, "8,10 7,9 6,8 5,7")]
    [InlineData(1.0, false, 4, 9, 10, 9, "5,9 6,9 7,9 8,9 9,9 10,9")]
    [InlineData(1.0, false, 5, 7, 9, 11, "6,8 6,9 7,10 8,11 9,11")]
    [InlineData(1.0, false, 9, 11, 5, 7, "8,10 7,10 6,9 5,8 5,7")]
    [InlineData(0.15, true, 4, 9, 11, 9, "5,9 6,9 7,9 8,9 9,9 10,9")]
    [InlineData(0.15, true, 5, 7, 10, 12, "6,8 7,9 8,10 9,11")]
    [InlineData(0.15, true, 9, 11, 4, 6, "8,10 7,9 6,8 5,7")]
    [InlineData(0.4, true, 4, 9, 11, 9, "5,9 6,9 7,9 8,9 9,9 10,9")]
    [InlineData(0.4, true, 5, 7, 10, 12, "6,8 7,9 8,10 9,11")]
    [InlineData(0.4, true, 9, 11, 4, 6, "8,10 7,9 6,8 5,7")]
    [InlineData(0.5, true, 4, 9, 11, 9, "5,9 6,9 7,9 8,8 9,8 10,9")]
    [InlineData(0.5, true, 5, 7, 10, 12, "6,8 6,9 7,10 8,11 9,12")]
    [InlineData(0.5, true, 9, 11, 4, 6, "8,10 7,9 6,8 5,7")]
    [InlineData(0.8, true, 4, 9, 11, 9, "5,9 6,9 7,9 8,8 9,8 10,9")]
    [InlineData(0.8, true, 5, 7, 10, 12, "6,8 6,9 7,10 8,11 9,12")]
    [InlineData(0.8, true, 9, 11, 4, 6, "8,10 7,9 6,8 5,7")]
    [InlineData(1.0, true, 4, 9, 11, 9, "5,9 6,9 7,8 8,8 9,8 10,9")]
    [InlineData(1.0, true, 5, 7, 10, 12, "6,8 6,9 7,10 8,11 9,12")]
    [InlineData(1.0, true, 9, 11, 4, 6, "8,10 7,10 6,9 5,8 4,7")]
    public void AFurniCrossesOrPassesOneFurniLikeAWalkingUser(double furniHeight, bool user, int x, int y, int targetX, int targetY, string route)
    {
        Dictionary<Point, double> heights = new() { [new(7, 9)] = furniHeight };

        if (!user) {
            heights[new(targetX, targetY)] = 1;
        }

        var path = Path(new(targetX, targetY), user, new(1, 1), heights, []);
        var tiles = Enumerable.Range(1, route.Split(' ').Length).Select(steps => path.Walk(new(x, y), steps)).Select(tile => $"{tile.X},{tile.Y}");

        Assert.Equal(route, string.Join(' ', tiles));
    }

    private static WiredMoveTowardsPath Path(Point target, bool user, Size size, Dictionary<Point, double> heights, HashSet<Point> blocked)
    {
        return new(target, user, size, new(16, 16), tile => Cells(tile).All(cell => cell.X is >= 4 and <= 11 && cell.Y is >= 1 and <= 13 && !blocked.Contains(cell)),
            tile => Cells(tile).Max(cell => heights.GetValueOrDefault(cell)));

        IEnumerable<Point> Cells(Point tile) => from x in Enumerable.Range(tile.X, size.Width) from y in Enumerable.Range(tile.Y, size.Height) select new Point(x, y);
    }
}
