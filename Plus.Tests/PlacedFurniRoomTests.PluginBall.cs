using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.Plugins;
using Plus.HabboHotel.Items.Wired;
using Plus.HabboHotel.Rooms.Games.Football;
using Xunit;

namespace Plus.Tests;

// Balls of plugins: the hotel's own ball logic with the numbers of the plugin.
public partial class PlacedFurniRoomTests
{
    [Fact]
    public void APluginBallFliesWithItsOwnPowerStatesAndStepTime()
    {
        using var balls = new PluginBalls();
        var (ball, kicker) = KickPitch(ballX: 2, ballY: 2, kickerX: 1);
        balls.Make(ball, new BallParameters { KickPower = 4, StepMilliseconds = 300, States = ["0", "x", "y", "z"] });

        Step(kicker, 2, 2, lastStep: true);

        Assert.Equal((3, 2, "z", 2), BallAt(ball));
        Assert.Equal(new[] { (4, 2, "y"), (5, 2, "x"), (6, 2, "x") }, RunBall(ball));
        Assert.Equal(new[] { 100.0, 150, 300 }, _ballDelays);
    }

    [Fact]
    public void APluginBallIsDribbledWithItsOwnPower()
    {
        using var balls = new PluginBalls();
        var (ball, kicker) = KickPitch(ballX: 2, ballY: 2, kickerX: 1);
        balls.Make(ball, new BallParameters { DribblePower = 3 });

        Step(kicker, 2, 2, lastStep: false);

        Assert.Equal((3, 2, "22", 2), BallAt(ball));
        Assert.Equal(new[] { (4, 2, "11"), (5, 2, "11") }, RunBall(ball));
    }

    [Theory]
    [InlineData(0, 8, "11")]
    [InlineData(2, 5, "33")]
    [InlineData(5, 3, "11")]
    public void APluginBallWeighsWhatItDoesAtAnAvatar(int choice, int endX, string endState)
    {
        using var balls = new PluginBalls();
        var (ball, kicker) = KickPitch(ballX: 2, ballY: 2, kickerX: 1);
        var bounds = new List<int>();
        Set("_soccer", new Soccer(_room, (delay, tick) => _ballTicks.Add((delay, tick)), bound =>
        {
            bounds.Add(bound);

            return choice;
        }));
        _room.GetSoccer().AddBall(ball);
        balls.Make(ball, new BallParameters { AvatarPass = 1, AvatarStop = 2, AvatarBounce = 3 });
        Player(2, 6, 2);

        Step(kicker, 2, 2, lastStep: true);
        RunBall(ball);

        Assert.Equal((endX, endState), (ball.GetX, ball.LegacyDataString));
        Assert.All(bounds, bound => Assert.Equal(6, bound));
    }

    [Fact]
    public void APluginBallTurnsAroundAtABlockedTileAtMostItsOwnNumberOfTimes()
    {
        using var balls = new PluginBalls();
        var (ball, kicker) = KickPitch(ballX: 5, ballY: 2, kickerX: 4);
        balls.Make(ball, new BallParameters { MaxTurns = 1 });
        Blocker(60, 6, 2);

        Step(kicker, 5, 2, lastStep: true);

        Assert.Equal((5, 2, "0"), (ball.GetX, ball.GetY, ball.LegacyDataString));
        Assert.Empty(RunBall(ball));
    }

    [Fact]
    public void AGoalFlashesForTheTimeOfThePluginBallAndIsToldToThePlugins()
    {
        using var balls = new PluginBalls();
        var (ball, kicker) = KickPitch(ballX: 8, ballY: 2, kickerX: 9);
        kicker.UserId = 7;
        balls.Make(ball, new BallParameters { GoalFlashMilliseconds = 700 });
        var goal = Goal(61, 6, 2, rotation: 2, InteractionType.FootballGoalRed);
        Set("_achievements", new TestRoomAchievements((_, _, _) => { }));
        var (plugins, events) = PluginsInTheRoom();
        plugins.PlayerLoggedIn(_client.GetHabbo());
        events.Forget();

        Step(kicker, 8, 2, lastStep: true);
        RunBallUntil(ball, () => ball.GetX == 6);

        Assert.Equal("1", goal.LegacyDataString);
        Assert.Equal([$"goal room {RoomId} ball {ball.Id} team 1 player 7"], events.Seen);
        RunBall(ball);
        Assert.Contains(700.0, _ballDelays);
        Assert.DoesNotContain(2000.0, _ballDelays);
        Assert.Equal("0", goal.LegacyDataString);
    }

    [Fact]
    public void TheHotelsOwnBallsKeepTheirNumbersAndAPluginBallHasItsOwn()
    {
        using var balls = new PluginBalls();
        var ball = Furni(50, InteractionType.Football, WiredBoxType.None);
        var puck = Furni(51, InteractionType.Football, WiredBoxType.None);
        puck.Definition.ItemName = "es_puck";
        var own = Furni(52, InteractionType.Football, WiredBoxType.None);
        var numbers = new BallParameters { KickPower = 3 };
        balls.Make(own, numbers);

        Assert.Same(BallParameters.Default, BallParameters.For(ball));
        Assert.Equal(9, BallParameters.For(puck).KickPower);
        Assert.Same(numbers, BallParameters.For(own));
        Assert.Equal(("55", "11"), (BallParameters.Default.State(5), BallParameters.Default.State(1)));
    }

    /// <summary>Plugin balls in the furni table of plugins for one test. They are removed again at the end.</summary>
    private sealed class PluginBalls : IDisposable
    {
        private static int _next;
        private readonly List<string> _names = [];

        /// <summary>Makes the furni a ball of a plugin with these numbers.</summary>
        public void Make(Item ball, BallParameters numbers)
        {
            var name = $"tball_ball{Interlocked.Increment(ref _next)}";
            ball.Definition.InteractionName = name;
            PluginFurni.Add(new PluginBall(name, "tball", numbers));
            _names.Add(name);
        }

        public void Dispose()
        {
            foreach (var name in _names) {
                PluginFurni.Remove(name);
            }
        }
    }
}
