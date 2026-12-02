using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.Plugins;
using Plus.HabboHotel.Items.Wired.Configuration;
using Plus.Plugin.Protocol;
using Plus.Plugins;
using Xunit;

namespace Plus.Tests.Plugins;

public sealed class PluginFurniRegistrationsTests : IDisposable
{
    private static int _next;
    private readonly string _plugin = $"tfreg{Interlocked.Increment(ref _next)}";
    private readonly MemoryPluginRegistrationStore _store = new();

    [Fact]
    public void InteractionsAndBallsOfAPluginAreKeptAndPutInTheFurniTable()
    {
        var registrations = new PluginRegistrations(_store);

        var (interactions, balls, added) = registrations.RegisterFurni(_plugin, [Interaction("lamp", FurniHookStep.Use | FurniHookStep.WalkOn)],
            [Ball("ball") with { KickPower = 9, States = ["0", "1", "2"] }]);

        Assert.True(Assert.Single(interactions).Accepted);
        Assert.True(Assert.Single(balls).Accepted);
        Assert.Equal([Name("lamp"), Name("ball")], added);
        Assert.True(PluginFurni.TryGetInteraction(Name("lamp"), out var lamp));
        Assert.Equal((_plugin, FurniHookStep.Use | FurniHookStep.WalkOn), (lamp.PluginId, lamp.Steps));
        Assert.True(PluginFurni.TryGetBall(Name("ball"), out var ball));
        Assert.Equal((9, 500, 3), (ball.Parameters.KickPower, ball.Parameters.StepMilliseconds, ball.Parameters.States.Length));
        Assert.Equal(["ball", "interaction"], _store.Load().Select(row => row.Kind).Order());
    }

    public static TheoryData<string> Refused() =>
    [
        "foreign name", "uppercase name", "no step", "unknown step", "name of a Wired box", "interaction that was a ball",
        "no kick power", "too much kick power", "short step time", "no avatar weight", "negative avatar weight", "no turns", "long goal flash", "too many states",
        "long state", "same name twice",
    ];

    [Theory]
    [MemberData(nameof(Refused))]
    public void AnInteractionOrBallThatBreaksARuleIsRefusedAndNotKept(string rule)
    {
        var registrations = new PluginRegistrations(_store);
        registrations.Register(_plugin, [new(Name("box"), WiredBoxKind.Effect, 0, 0, false, -1, WiredEditorWay.Form, "", [])]);
        registrations.RegisterFurni(_plugin, [], [Ball("kept")]);
        var kept = _store.Load().Select(row => row.Name).Order().ToList();
        FurniInteractionSpec[] interactions = rule switch
        {
            "foreign name" => [Interaction("a", FurniHookStep.Use) with { Name = "other_a" }],
            "uppercase name" => [Interaction("a", FurniHookStep.Use) with { Name = _plugin + "_A" }],
            "no step" => [Interaction("a", FurniHookStep.None)],
            "unknown step" => [Interaction("a", (FurniHookStep)64)],
            "name of a Wired box" => [Interaction("box", FurniHookStep.Use)],
            "interaction that was a ball" => [Interaction("kept", FurniHookStep.Use)],
            "same name twice" => [Interaction("a", FurniHookStep.Use), Interaction("a", FurniHookStep.WalkOn)],
            _ => [],
        };
        BallSpec[] balls = rule switch
        {
            "no kick power" => [Ball("a") with { KickPower = 0 }],
            "too much kick power" => [Ball("a") with { KickPower = 21 }],
            "short step time" => [Ball("a") with { StepMilliseconds = 59 }],
            "no avatar weight" => [Ball("a") with { AvatarPass = 0, AvatarStop = 0, AvatarBounce = 0 }],
            "negative avatar weight" => [Ball("a") with { AvatarStop = -1 }],
            "no turns" => [Ball("a") with { MaxTurns = 0 }],
            "long goal flash" => [Ball("a") with { GoalFlashMilliseconds = 10_001 }],
            "too many states" => [Ball("a") with { States = [.. Enumerable.Repeat("1", FurniLimits.MostStates + 1)] }],
            "long state" => [Ball("a") with { States = [new string('1', WiredLimits.LongestState + 1)] }],
            _ => [],
        };

        var (interactionOutcomes, ballOutcomes, added) = registrations.RegisterFurni(_plugin, interactions, balls);

        Assert.False(interactionOutcomes.Concat(ballOutcomes).Last().Accepted);
        Assert.NotEmpty(interactionOutcomes.Concat(ballOutcomes).Last().Error);
        Assert.Equal(kept, _store.Load().Select(row => row.Name).Order().Where(name => name != Name("a")));
        Assert.False(PluginFurni.TryGetInteraction(Name("kept"), out _));
        Assert.True(PluginFurni.TryGetBall(Name("kept"), out _));

        if (rule != "same name twice") {
            Assert.Empty(added);
            Assert.False(PluginFurni.TryGetInteraction(Name("a"), out _));
            Assert.False(PluginFurni.TryGetBall(Name("a"), out _));
        }
    }

    [Fact]
    public void KeptInteractionsAndBallsComeBackAfterARestartAndMakeTheirFurniBalls()
    {
        new PluginRegistrations(_store).RegisterFurni(_plugin, [Interaction("lamp", FurniHookStep.Move)], [Ball("ball") with { MaxTurns = 5 }]);
        Dispose();

        PluginRegistrations.Fill(_store.Load());

        Assert.Equal(FurniHookStep.Move, PluginFurni.Interactions[Name("lamp")].Steps);
        Assert.Equal(5, PluginFurni.Balls[Name("ball")].Parameters.MaxTurns);
        Assert.Equal(InteractionType.Football, ItemDataManager.ReadInteractionType("any_ball", Name("ball")));
        Assert.Equal(InteractionTypes.GetTypeFromString(Name("lamp")), ItemDataManager.ReadInteractionType("any_lamp", Name("lamp")));
    }

    [Fact]
    public void AFurniOfANewBallNameBecomesABall()
    {
        var definition = new ItemDefinition { ItemName = "any_ball", InteractionName = Name("ball"), InteractionType = InteractionType.None };
        new PluginRegistrations(_store).RegisterFurni(_plugin, [], [Ball("ball")]);

        Assert.Equal(1, ItemDataManager.RefreshInteractions([definition], [Name("ball")]));

        Assert.Equal(InteractionType.Football, definition.InteractionType);
    }

    [Fact]
    public void OnlyThePluginsOwnKnownBallsGetNewNumbers()
    {
        var registrations = new PluginRegistrations(_store);
        registrations.RegisterFurni(_plugin, [Interaction("lamp", FurniHookStep.Use)], [Ball("ball")]);

        var outcomes = registrations.TuneBalls(_plugin, [Ball("ball") with { KickPower = 12 }, Ball("lamp"), Ball("unknown"), Ball("ball") with { KickPower = 0 }]);
        var foreign = Assert.Single(registrations.TuneBalls(_plugin + "x", [Ball("ball") with { KickPower = 3 }]));

        Assert.Equal([true, false, false, false], outcomes.Select(outcome => outcome.Accepted));
        Assert.False(foreign.Accepted);
        Assert.Equal(12, PluginFurni.Balls[Name("ball")].Parameters.KickPower);
        Dispose();
        PluginRegistrations.Fill(_store.Load());
        Assert.Equal(12, PluginFurni.Balls[Name("ball")].Parameters.KickPower);
    }

    [Fact]
    public void ForgetRemovesTheInteractionsAndBallsOfOnePlugin()
    {
        var registrations = new PluginRegistrations(_store);
        registrations.RegisterFurni(_plugin, [Interaction("lamp", FurniHookStep.Use)], [Ball("ball")]);

        Assert.Equal(2, registrations.Forget(_plugin));

        Assert.Empty(_store.Load());
        Assert.False(PluginFurni.TryGetInteraction(Name("lamp"), out _));
        Assert.False(PluginFurni.TryGetBall(Name("ball"), out _));
    }

    public void Dispose()
    {
        foreach (var name in PluginFurni.Interactions.Keys.Concat(PluginFurni.Balls.Keys).Where(name => name.StartsWith(_plugin + "_", StringComparison.Ordinal)).ToList()) {
            PluginFurni.Remove(name);
        }

        foreach (var name in WiredBoxRegistry.Plugins.Keys.Where(name => name.StartsWith(_plugin + "_", StringComparison.Ordinal)).ToList()) {
            WiredBoxRegistry.RemovePlugin(name);
        }
    }

    private string Name(string name) => $"{_plugin}_{name}";

    private FurniInteractionSpec Interaction(string name, FurniHookStep steps) => new(Name(name), 0, 0, steps);

    private BallSpec Ball(string name) => new(Name(name), 6, 1, 500, [], 1, 1, 1, 2, 2000);
}
