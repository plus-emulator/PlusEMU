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

[FurniInteraction("demo_loud")]
public sealed class LoudLamp : IFurniInteraction
{
    public void OnUse(FurniUse use, RoomActions actions)
    {
        actions.Effect(use.Avatar.Id, 100_000);
        actions.HandItem(use.Avatar.Id, -1);
        actions.Whisper(use.Avatar.Id, new string('a', 401));
        actions.Say(use.Avatar.Id, "");
        actions.Alert(use.Avatar.Id, "");
        actions.SetState(use.Furni.Id, new string('s', 65));
        actions.MoveFurni(use.Furni.Id, new(1, 1), 9);
        actions.JoinTeam(use.Avatar.Id, GameTeam.Red);
        actions.LeaveTeam(use.Avatar.Id);
        actions.AddScore(GameTeam.Red, 5);
        actions.Effect(use.Avatar.Id, 99_999);
    }
}

[WiredEffect("demo_greet", Needs = HookContext.Actor)]
public sealed class GreetEffect : IWiredEffect
{
    public WiredEditor Editor => WiredEditor.Form(new AvatarSourceField("Avatars"));

    public void Run(WiredHook hook, RoomActions actions) => actions.Whisper(hook.Actor?.Id ?? new(0), $"hi {hook.Actor?.Name ?? "nobody"}");
}

[WiredEffect("demo_broken")]
public sealed class BrokenEffect : IWiredEffect
{
    public void Run(WiredHook hook, RoomActions actions) => throw new InvalidOperationException("broken");
}

[WiredEffect("demo_paint", Needs = HookContext.PickedFurni)]
public sealed class PaintEffect : IWiredEffect
{
    public WiredEditor Editor => WiredEditor.Form(new TextField("State", 64), new FurniPickerField("Furni", 10));

    public void Run(WiredHook hook, RoomActions actions)
    {
        foreach (var furni in hook.PickedFurni) {
            actions.SetState(furni.Id, hook.Settings.Text);
        }
    }
}

[FurniInteraction("demo_neighbour")]
public sealed class NeighbourSwitch : IFurniInteraction
{
    public void OnUse(FurniUse use, RoomActions actions) => actions.SetState(new(71), use.Request == 0 ? "on" : "1");
}

[WiredEffect("demo_plain")]
[FurniDefinition("demo_plain")]
public sealed class NotAnEffect;

[WiredTrigger("demo_keyed", MatchSlot = 3)]
[FurniDefinition("demo_keyed")]
public sealed class TriggerWithoutItsField : IWiredTrigger;

[WiredTrigger("demo_counted", MatchSlot = 3)]
[FurniDefinition("demo_counted")]
public sealed class TriggerWithItsField : IWiredTrigger
{
    public WiredEditor Editor => WiredEditor.Form(new NumberField("Count", 3, 0, 10, 1));
}

[WiredCondition("demo_late")]
[FurniDefinition("demo_late")]
public sealed class ConditionWithADelay : IWiredCondition
{
    public WiredEditor Editor => WiredEditor.Form(new DelayField("Wait"));

    public bool Check(WiredHook hook) => true;
}

[WiredEffect("demo_busy")]
public sealed class EffectWithTwoTexts : IWiredEffect
{
    public WiredEditor Editor => WiredEditor.Form(new TextField("One", 10), new TextField("Two", 10));

    public void Run(WiredHook hook, RoomActions actions) { }
}

[WiredEffect("demo_same_slot")]
public sealed class EffectWithOneSlotTwice : IWiredEffect
{
    public WiredEditor Editor => WiredEditor.Form(new NumberField("One", 2, 0, 5, 0), new CheckField("Two", 2, false));

    public void Run(WiredHook hook, RoomActions actions) { }
}

[WiredEffect("demo_bad_range")]
public sealed class EffectWithABadDefault : IWiredEffect
{
    public WiredEditor Editor => WiredEditor.Form(new NumberField("Power", 0, 1, 5, 9));

    public void Run(WiredHook hook, RoomActions actions) { }
}

[WiredEffect("demo_own_editor")]
public sealed class EffectWithABadEditorName : IWiredEffect
{
    public WiredEditor Editor => WiredEditor.Client("no spaces please");

    public void Run(WiredHook hook, RoomActions actions) { }
}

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

    private static WiredHook Hook(AvatarInfo actor, string text = "", params FurniInfo[] picked) => new(Fake.Lobby.Id, new([], text, [.. picked.Select(furni => furni.Id)], TimeSpan.Zero),
        new(WiredEventKinds.WalksOnFurni, "", GameTeam.None, 0, "", 0), actor, null, [], [], picked, [], false, []);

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

    [Fact]
    public async Task AnInteractionAnswerHoldsNoActionThatTheEmulatorDrops()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(LoudLamp));

        var actions = await hotel.UseInteractionAsync(new(Fake.Lobby.Id, Lamp with { InteractionName = "demo_loud" }, Frank, 0, true));

        Assert.Equal([new RoomAction("Effect", Frank.Id, Number: 99_999)], actions);
        Assert.Contains(new LogLine(PluginLogLevel.Warning, "The emulator drops the action JoinTeam: A furni interaction cannot change teams or scores."), hotel.Log);
        Assert.Contains(new LogLine(PluginLogLevel.Warning, "The emulator drops the action Whisper: A text has 1 to 400 characters."), hotel.Log);
    }

    [Fact]
    public async Task TheActionListOfAnEffectHoldsNoActionThatTheEmulatorDrops()
    {
        await using var hotel = await Fake.Start<DemoPlugin>();
        var actions = hotel.NewActions();

        actions.AddScore(GameTeam.Red, 0);
        actions.AddScore(GameTeam.Red, 1001);
        actions.AddScore(GameTeam.None, 5);
        actions.JoinTeam(Frank.Id, GameTeam.None);
        actions.Alert(Frank.Id, "");
        actions.SetState(Lamp.Id, new string('s', 65));
        actions.AddScore(GameTeam.Blue, -1000);
        actions.JoinTeam(Frank.Id, GameTeam.Yellow);
        actions.MoveFurni(Lamp.Id, new(1, 1));

        Assert.Equal(
        [
            new RoomAction("AddScore", Number: -1000, Team: GameTeam.Blue),
            new RoomAction("JoinTeam", Frank.Id, Team: GameTeam.Yellow),
            new RoomAction("MoveFurni", Furni: Lamp.Id, Tile: new(1, 1)),
        ], actions.Actions);
        Assert.Contains(new LogLine(PluginLogLevel.Warning, "The emulator drops the action AddScore: A score goes to a team, with 1 to 1000 points or -1 to -1000 points."), hotel.Log);
    }

    [Fact]
    public async Task AnEffectRunsOnceForEachAvatarOfItsSource()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(GreetEffect));
        var ann = Frank with { Id = new(5), Name = "Ann" };
        var bob = Frank with { Id = new(6), Name = "Bob" };

        var fromSource = await hotel.RunEffectAsync<GreetEffect>(Hook(Frank), ann, bob);
        var fromEvent = await hotel.RunEffectAsync<GreetEffect>(Hook(Frank));

        Assert.Equal([new RoomAction("Whisper", ann.Id, Text: "hi Ann"), new RoomAction("Whisper", bob.Id, Text: "hi Bob")], fromSource);
        Assert.Equal([new RoomAction("Whisper", Frank.Id, Text: "hi Frank")], fromEvent);
    }

    [Fact]
    public async Task AnEffectThatFailsDoesNothingAndARefusedEffectIsNotRun()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(options => options.ThrowFailures = false, typeof(BrokenEffect), typeof(EffectWithABadDefault));

        Assert.Equal([], await hotel.RunEffectAsync<BrokenEffect>(Hook(Frank), Frank, Frank with { Id = new(5) }));
        Assert.Equal("Wired effect demo_broken", Assert.Single(hotel.Failures).What);
        Assert.Null(await hotel.RunEffectAsync<EffectWithABadDefault>(Hook(Frank)));
    }

    [Fact]
    public async Task AnEffectWritesAnyStateOnlyIntoFurniOfAnInteractionOfThePlugin()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(DemoLamp), typeof(PaintEffect));
        FurniInfo[] picked =
        [
            Lamp,
            Lamp with { Id = new(71), InteractionName = "default", State = "0" },
            Lamp with { Id = new(72), InteractionName = "wf_act_toggle_state", State = "0" },
            Lamp with { Id = new(73), InteractionName = "demo_paint", State = "0" },
            Lamp with { Id = new(74), ItemName = "wf_floor_switch1", InteractionName = "switch", State = "0" },
            Lamp with { Id = new(75), InteractionName = "default", State = "Frank wins" },
        ];

        var text = await hotel.RunEffectAsync<PaintEffect>(Hook(Frank, "on", picked));
        var number = await hotel.RunEffectAsync<PaintEffect>(Hook(Frank, "1", picked));

        Assert.Equal([Lamp.Id], text!.Select(action => action.Furni!.Value));
        Assert.Equal([Lamp.Id, new FurniId(71)], number!.Select(action => action.Furni!.Value));
        Assert.Contains(new LogLine(PluginLogLevel.Warning, "The emulator drops the action SetState: A Wired box takes no state from a plugin."), hotel.Log);
    }

    [Fact]
    public async Task AnInteractionWritesOnlyANumberStateIntoAnotherFurni()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(NeighbourSwitch));
        var room = hotel.Rooms.AddRoom(Fake.Lobby);
        room.Furni.Add(Lamp with { Id = new(71), InteractionName = "default", State = "0" });
        var use = new FurniUse(Fake.Lobby.Id, Lamp with { InteractionName = "demo_neighbour" }, Frank, 0, true);

        Assert.Equal([], await hotel.UseInteractionAsync(use));
        Assert.Equal([new RoomAction("SetState", Furni: new(71), Text: "1")], await hotel.UseInteractionAsync(use with { Request = 1 }));
    }

    [Fact]
    public async Task AWiredBoxThatTheEmulatorRefusesIsNotRegistered()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(NotAnEffect), typeof(TriggerWithoutItsField), typeof(TriggerWithItsField), typeof(ConditionWithADelay),
            typeof(EffectWithTwoTexts), typeof(EffectWithOneSlotTwice), typeof(EffectWithABadDefault), typeof(EffectWithABadEditorName));

        Assert.Equal(["demo_counted"], hotel.FurnitureRows.Select(row => row.ItemName));
        Assert.Equal(
        [
            "NotAnEffect has a Wired attribute but does not implement IWiredEffect. It is not added.",
            "The Wired box 'demo_keyed' was not added: The key of a trigger must be the slot of one of its fields.",
            "The Wired box 'demo_late' was not added: Only an effect has a delay.",
            "The Wired box 'demo_busy' was not added: A box has at most one field of the kind Text.",
            "The Wired box 'demo_same_slot' was not added: Each number field has its own slot from 0 to 15.",
            "The Wired box 'demo_bad_range' was not added: The field 'Power' has no valid range or default.",
            "The Wired box 'demo_own_editor' was not added: The editor name has 1 to 64 letters, digits, dots, hyphens and underscores.",
            "The furniture row 'demo_plain' was not added: The row names an interaction, a ball or a Wired box that this plugin did not register.",
            "The furniture row 'demo_keyed' was not added: The row names an interaction, a ball or a Wired box that this plugin did not register.",
            "The furniture row 'demo_late' was not added: The row names an interaction, a ball or a Wired box that this plugin did not register.",
        ], hotel.Log.Where(line => line.Level == PluginLogLevel.Warning).Select(line => line.Message));
    }
}
