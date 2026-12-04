using Plus.HabboHotel.Items.Plugins;
using Plus.Plugin.Protocol;
using Plus.Plugins;
using Xunit;

namespace Plus.Tests.Plugins;

/// <summary>Furni interactions, balls and furniture rows of plugins that run in a real plugin process.</summary>
public sealed class PluginFurniTests
{
    [Fact]
    public async Task ThePluginRegistersItsInteractionsBallsAndRows()
    {
        await using var harness = await new PluginHarness().Add("furnisher").Started();
        await harness.WaitFor("furnisher", PluginState.Active);

        Assert.True(PluginFurni.TryGetInteraction("furnisher_lamp", out var lamp));
        Assert.Equal(("furnisher", FurniHookStep.All), (lamp.PluginId, lamp.Steps));
        Assert.Equal(FurniHookStep.Use, PluginFurni.Interactions["furnisher_slow"].Steps);
        Assert.True(harness.Manager.TryFurniBinding("furnisher_lamp", out var binding));
        Assert.Equal("furnisher", binding.PluginId);
        Assert.True(PluginFurni.TryGetBall("furnisher_ball", out var ball));
        Assert.Equal((8, 300, 3, 9), (ball.Parameters.KickPower, ball.Parameters.StepMilliseconds, ball.Parameters.AvatarBounce, ball.Parameters.States.Length));
        Assert.False(PluginFurni.TryGetBall("furnisher_flat", out _));
        Assert.False(PluginFurni.TryGetInteraction("other_lamp", out _));
        Assert.Contains(harness.Hotel.Logs, line => line.Plugin == "furnisher" && line.Message.Contains("other_lamp"));
        Assert.Contains(harness.Hotel.Logs, line => line.Plugin == "furnisher" && line.Message.Contains("furnisher_flat"));
        Assert.Contains(harness.Hotel.Logs, line => line.Plugin == "furnisher" && line.Message.Contains("furnisher_plain"));
        Assert.Contains("furnisher_lamp", harness.Hotel.FurniNamesAdded);
        Assert.Contains("furnisher_ball", harness.Hotel.FurniNamesAdded);

        var row = harness.Hotel.FurniRows["furnisher_lamp"];
        Assert.Equal(("furnisher", "furnisher_lamp", "Lamp", 2, 1, false), (row.Plugin, row.Row.InteractionName, row.Row.PublicName, row.Row.Width, row.Row.Length, row.Row.CanStack));
        Assert.True(harness.Hotel.FurniRows["furnisher_ball"].Row.CanWalk);
        Assert.False(harness.Hotel.FurniRows.ContainsKey("furnisher_slow"));
        Assert.False(harness.Hotel.FurniRows.ContainsKey("furnisher_plain"));
        Assert.True(PluginFurni.TryGetBall("furnisher_wallball", out _));
        Assert.False(harness.Hotel.FurniRows.ContainsKey("furnisher_wallball"));
        Assert.Contains(harness.Hotel.Logs, line => line.Plugin == "furnisher" && line.Message.Contains("furnisher_wallball") && line.Message.Contains("floor"));
        Assert.Contains(harness.Hotel.Audits, audit => audit.Plugin == "furnisher" && audit.Text.Contains("furnisher_lamp"));
        Assert.DoesNotContain(harness.Hotel.Audits, audit => audit.Text.Contains("furnisher_slow"));
    }

    [Fact]
    public async Task ANewSettingGivesTheBallNewNumbers()
    {
        await using var harness = await new PluginHarness().Add("furnisher").Started();
        await harness.WaitFor("furnisher", PluginState.Active);

        harness.Manager.SettingChanged("furnisher.kick_power", "11");

        await PluginHarness.Until(() => PluginFurni.Balls["furnisher_ball"].Parameters.KickPower == 11, "the ball has the new kick power");
    }

    [Fact]
    public async Task AGoalReachesThePluginAsAnEvent()
    {
        await using var harness = await new PluginHarness().Add("furnisher").Started();
        await harness.WaitFor("furnisher", PluginState.Active);

        new PluginEvents(harness.Manager).BallScored(new BallGoal(15, new(50, 3, "furnisher_ball", "furnisher_ball", 1, 2, 1, 1, 0, 0, "11", 42), 1, 0));

        await PluginHarness.Until(() => harness.Hotel.Logs.Any(line => line.Plugin == "furnisher" && line.Message == "goal 15 furnisher_ball Red nobody"), "the plugin heard of the goal");
    }

    [Fact]
    public async Task AStoppedPluginLosesItsBindingsAndKeepsItsInteractionsAndBalls()
    {
        await using var harness = await new PluginHarness().Add("furnisher").Started();
        await harness.WaitFor("furnisher", PluginState.Active);

        await harness.Manager.DisableAsync("furnisher");

        Assert.False(harness.Manager.TryFurniBinding("furnisher_lamp", out _));
        Assert.True(PluginFurni.TryGetInteraction("furnisher_lamp", out _));
        Assert.True(PluginFurni.TryGetBall("furnisher_ball", out _));

        await harness.Manager.EnableAsync("furnisher");
        await harness.WaitFor("furnisher", PluginState.Active);

        Assert.True(harness.Manager.TryFurniBinding("furnisher_lamp", out _));
    }

    [Fact]
    public async Task TheCustomBallExampleLoadsAndRegistersItsBallAndRow()
    {
        await using var harness = await new PluginHarness().Add("customball").Started();
        await harness.WaitFor("customball", PluginState.Active);

        Assert.True(PluginFurni.TryGetBall("customball_ball", out var ball));
        Assert.Equal((8, 2, 350, 2, 3, 9), (ball.Parameters.KickPower, ball.Parameters.DribblePower, ball.Parameters.StepMilliseconds, ball.Parameters.AvatarBounce,
            ball.Parameters.MaxTurns, ball.Parameters.States.Length));
        Assert.Equal(("Custom ball", true, false), (harness.Hotel.FurniRows["customball_ball"].Row.PublicName, harness.Hotel.FurniRows["customball_ball"].Row.CanWalk,
            harness.Hotel.FurniRows["customball_ball"].Row.CanStack));
    }

    [Fact]
    public async Task TheGuideSampleStartsInAPluginProcess()
    {
        await using var harness = await new PluginHarness().Add("guide").Started();
        await harness.WaitFor("guide", PluginState.Active);

        Assert.True(harness.Manager.TryFurniBinding("guide_helicopter", out _));
    }

    [Fact]
    public async Task TheWiredExamplesGetTheFurnitureRowsOfTheirBoxes()
    {
        await using var harness = await new PluginHarness().Add("collision").Started();
        await harness.WaitFor("collision", PluginState.Active);

        foreach (var name in new[] { "collision_avatars_meet", "collision_actor_near_avatar", "collision_hit_picked" }) {
            Assert.True(harness.Hotel.FurniRows.TryGetValue(name, out var row), name);
            Assert.Equal(name, row.Row.InteractionName);
        }
    }
}
