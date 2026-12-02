using Plus.Plugin;
using Plus.Plugin.Testing;
using Xunit;

namespace Plus.Tests.PluginTesting;

[FurniInteraction("demo_lamp")]
[FurniDefinition("demo_lamp", PublicName = "Lamp", Width = 2, CanStack = false)]
public sealed class DemoLamp : IFurniInteraction
{
    public void OnUse(FurniUse use, RoomActions actions) => actions.SetState(use.Furni.Id, use.HasRights ? "on" : "off");

    public void OnWalkOn(FurniStep step, RoomActions actions) => actions.HandItem(step.Avatar.Id, 11);

    public void OnMove(FurniMove move, RoomActions actions) => actions.Whisper(new(1), $"from {move.From.X},{move.From.Y} turned {move.FromRotation}");
}

[FurniInteraction("demo_caller")]
public sealed class CallingLamp(IPlayers players) : IFurniInteraction
{
    public void OnUse(FurniUse use, RoomActions actions) => players.ProfileAsync(use.Avatar.Name).AsTask().GetAwaiter().GetResult();
}

[FurniInteraction("demo_idle")]
public sealed class IdleLamp : IFurniInteraction;

[FurniInteraction("other_lamp")]
public sealed class ForeignLamp : IFurniInteraction
{
    public void OnUse(FurniUse use, RoomActions actions) { }
}

[Settings]
public sealed class KickSettings
{
    public int KickPower { get; set; } = 8;
}

[FurniBall("demo_ball")]
[FurniDefinition("demo_ball", PublicName = "Ball", CanWalk = true)]
public sealed class DemoBall(ISettings<KickSettings> settings) : IFurniBall
{
    public BallParameters Parameters => new() { KickPower = settings.Value.KickPower, StepMilliseconds = 300, States = ["0", "a", "b"] };
}

[FurniBall("demo_flat")]
public sealed class FlatBall : IFurniBall
{
    public BallParameters Parameters => new() { KickPower = 0 };
}

[FurniDefinition("demo_rowless", PublicName = "No box")]
public sealed class Rowless;

[WiredTrigger("demo_bell")]
[FurniDefinition("demo_bell_box", PublicName = "A public name that is much longer than the fifty six characters that a row may have")]
public sealed class BellTrigger : IWiredTrigger;

[WiredEffect("demo_ring")]
[FurniDefinition("demo_ring", PublicName = "Ring", Kind = FurniKind.Wall)]
public sealed class RingEffect : IWiredEffect
{
    public void Run(WiredHook hook, RoomActions actions) => actions.FireTrigger<BellTrigger>(hook.Actor?.Id, key: 3);
}

public sealed class OtherTrigger : IWiredTrigger;

public sealed class GoalLog(IPluginLog log) : IEventHandler<BallScored>
{
    public ValueTask HandleAsync(BallScored e, EventContext context)
    {
        log.Info($"goal {e.Ball.ItemName} {e.Team} {e.Player?.Name ?? "nobody"}");

        return ValueTask.CompletedTask;
    }
}

public sealed class FakeFurniTests
{
    private static readonly FurniInfo Lamp = new(new(70), 30, "demo_lamp", "demo_lamp", new(2, 2), 2, 1, 1, 0, "off", new(1));
    private static readonly AvatarInfo Frank = new(new(4), new(1), "Frank", new(2, 2), 0, 2, GameTeam.None, 0, 0, false);

    [Fact]
    public async Task EachStepThatTheClassImplementsAnswersWithActions()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(DemoLamp));

        Assert.Equal([new RoomAction("SetState", Furni: Lamp.Id, Text: "on")], await hotel.UseInteractionAsync(new(Fake.Lobby.Id, Lamp, Frank, 0, true)));
        Assert.Equal([new RoomAction("HandItem", Avatar: Frank.Id, Number: 11)], await hotel.WalkOnInteractionAsync(new(Fake.Lobby.Id, Lamp, Frank)));
        Assert.Equal([new RoomAction("Whisper", Avatar: new(1), Text: "from 1,1 turned 6")],
            await hotel.MoveInteractionAsync(new(Fake.Lobby.Id, Lamp, new(1, 1), 6, new(1))));
    }

    [Fact]
    public async Task AStepThatTheClassDoesNotImplementIsNotAsked()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(DemoLamp));

        Assert.Null(await hotel.WalkOffInteractionAsync(new(Fake.Lobby.Id, Lamp, Frank)));
        Assert.Null(await hotel.PlaceInteractionAsync(new(Fake.Lobby.Id, Lamp, new(1))));
        Assert.Null(await hotel.UseInteractionAsync(new(Fake.Lobby.Id, Lamp with { InteractionName = "default" }, Frank, 0, false)));
    }

    [Fact]
    public async Task AnInteractionCannotMakeCalls()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(options => options.ThrowFailures = false, typeof(CallingLamp));

        var actions = await hotel.UseInteractionAsync(new(Fake.Lobby.Id, Lamp with { InteractionName = "demo_caller" }, Frank, 0, false));

        Assert.Equal([], actions);
        var failure = Assert.Single(hotel.Failures);
        Assert.Equal("furni interaction demo_caller", failure.What);
        Assert.Contains("A hook cannot make calls", failure.Exception.Message);
    }

    [Fact]
    public async Task AnInteractionThatTheEmulatorRefusesIsNotAsked()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(IdleLamp), typeof(ForeignLamp));

        Assert.Contains(new LogLine(PluginLogLevel.Warning, "The furni interaction 'demo_idle' was not added: An interaction implements at least one step, and only the known steps."), hotel.Log);
        Assert.Contains(new LogLine(PluginLogLevel.Warning, "The furni interaction 'other_lamp' was not added: A name starts with the plugin id and an underscore: 'demo_'."), hotel.Log);
        Assert.Null(await hotel.UseInteractionAsync(new(Fake.Lobby.Id, Lamp with { InteractionName = "other_lamp" }, Frank, 0, false)));
    }

    [Fact]
    public async Task ABallHasTheNumbersOfItsClassAndAChangedSettingChangesThem()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(DemoBall), typeof(KickSettings), typeof(FlatBall));

        Assert.Equal(8, hotel.Balls["demo_ball"].KickPower);
        Assert.Equal(["0", "a", "b"], hotel.Balls["demo_ball"].States!);
        Assert.False(hotel.Balls.ContainsKey("demo_flat"));
        Assert.Contains(new LogLine(PluginLogLevel.Warning, "The ball 'demo_flat' was not added: A ball has a kick power and a dribble power from 1 to 20."), hotel.Log);

        await hotel.ChangeSettingAsync("kick_power", "12");

        Assert.Equal(12, hotel.Balls["demo_ball"].KickPower);
    }

    [Fact]
    public async Task AGoalReachesThePlugin()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(GoalLog));
        var frank = await hotel.InLobby("Frank");

        await hotel.PublishAsync(new BallScored(Fake.Lobby.Id, Lamp with { ItemName = "demo_ball" }, GameTeam.Red, frank));

        Assert.Equal(new LogLine(PluginLogLevel.Info, "goal demo_ball Red Frank"), hotel.Log[^1]);
    }

    [Fact]
    public async Task FurnitureRowsFollowTheRulesOfTheEmulator()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(DemoLamp), typeof(DemoBall), typeof(KickSettings), typeof(Rowless), typeof(BellTrigger), typeof(RingEffect));

        Assert.Equal(
        [
            new FurnitureRow("demo_lamp", "demo_lamp", "Lamp", FurniKind.Floor, 2, 1, false, false, false),
            new FurnitureRow("demo_ball", "demo_ball", "Ball", FurniKind.Floor, 1, 1, true, false, true),
            new FurnitureRow("demo_ring", "demo_ring", "Ring", FurniKind.Wall, 1, 1, false, false, true),
        ], hotel.FurnitureRows);
        Assert.Contains(new LogLine(PluginLogLevel.Warning,
            "The furniture row 'demo_rowless' of Rowless was not added, because its class has no Wired box, furni interaction or ball."), hotel.Log);
        Assert.Contains(new LogLine(PluginLogLevel.Warning, "The furniture row 'demo_bell_box' was not added: A public name has at most 56 characters."), hotel.Log);
    }

    [Fact]
    public async Task AnEffectFiresOnlyTriggersOfItsPlugin()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(BellTrigger), typeof(RingEffect));
        var actions = hotel.NewActions();

        new RingEffect().Run(new(Fake.Lobby.Id, new([], "", [], TimeSpan.Zero), new("", "", GameTeam.None, 0, "", 0), Frank, null, [], [], [], [], false, []), actions);

        Assert.Equal([new RoomAction("FireTrigger", Avatar: Frank.Id, Number: 3, Text: "demo_bell")], actions.Actions);
        Assert.Throws<InvalidOperationException>(() => actions.FireTrigger<OtherTrigger>());

        for (var i = 1; i < 256; i++) {
            actions.Say(Frank.Id, "hi");
        }

        Assert.Throws<InvalidOperationException>(() => actions.Say(Frank.Id, "one too many"));
    }
}
