using System.Collections.Concurrent;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.DataFormat;
using Plus.HabboHotel.Items.Interactor;
using Plus.HabboHotel.Items.Plugins;
using Plus.HabboHotel.Items.Wired;
using Plus.HabboHotel.Items.Wired.Modern;
using Plus.HabboHotel.Items.Wired.Plugins;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.Games.Teams;
using Plus.HabboHotel.Users.Inventory.Furniture;
using Plus.Plugin.Protocol;
using Xunit;

namespace Plus.Tests;

// Furni interactions of plugins in a room, with a stand-in for the plugin layer that records each question and answers as the test says.
public partial class PlacedFurniRoomTests
{
    [Fact]
    public void AUseOfAPluginFurniAsksThePluginAndAppliesItsAnswer()
    {
        using var interactions = new PluginInteractions();
        var gate = FurniGate();
        var name = interactions.Add(FurniHookStep.Use | FurniHookStep.WalkOn);
        var lamp = PluginLamp(300, 2, 2, name);
        var actor = PluginActor(1, 0, 1);
        gate.Answer = _ => FurniAnswer(new WiredAction(WiredActionKind.SetState, 0, (int)lamp.Id, 0, 0, 0, "on"));

        Assert.IsType<InteractorPlugin>(lamp.Interactor);
        lamp.Interactor.OnTrigger(_client, lamp, 3, true);

        Assert.Equal("on", lamp.LegacyDataString);
        var asked = Assert.Single(gate.Asked).Request;
        Assert.Equal((FurniHookStep.Use, (int)RoomId, (int)lamp.Id, name, 7, 3, true),
            (asked.Step, asked.RoomId, asked.Furni.Id, asked.Furni.InteractionName, asked.PlayerId, asked.Request, asked.HasRights));
        Assert.Equal(actor.VirtualId, Assert.Single(asked.Avatar).Id);
    }

    [Fact]
    public void AStepThatThePluginDoesNotImplementIsTheStepOfAPlainFurni()
    {
        using var interactions = new PluginInteractions();
        var gate = FurniGate();
        var lamp = PluginLamp(300, 2, 2, interactions.Add(FurniHookStep.WalkOn));
        PluginActor(1, 0, 1);

        lamp.Interactor.OnTrigger(_client, lamp, 0, true);

        Assert.Equal("1", lamp.LegacyDataString);
        Assert.Empty(gate.Asked);
    }

    [Theory]
    [InlineData((int)PluginHookOutcome.NotRunning, "1")]
    [InlineData((int)PluginHookOutcome.NoAnswer, "0")]
    public void AFurniWhosePluginIsOffIsAPlainFurniAndOneWhosePluginIsLateStaysAsItIs(int given, string state)
    {
        using var interactions = new PluginInteractions();
        var gate = FurniGate();
        var lamp = PluginLamp(300, 2, 2, interactions.Add(FurniHookStep.Use));
        PluginActor(1, 0, 1);
        gate.Answer = _ => ((PluginHookOutcome)given, default);

        lamp.Interactor.OnTrigger(_client, lamp, 0, true);

        Assert.Equal(state, lamp.LegacyDataString);
        Assert.Single(gate.Asked);
    }

    [Fact]
    public void AFurniWhoseInteractionIsGoneIsAPlainFurni()
    {
        string name;
        Item lamp;

        using (var interactions = new PluginInteractions()) {
            name = interactions.Add(FurniHookStep.Use);
            lamp = PluginLamp(300, 2, 2, name);
        }

        PluginActor(1, 0, 1);

        Assert.IsType<InteractorGenericSwitch>(lamp.Interactor);
        lamp.Interactor.OnTrigger(_client, lamp, 0, true);
        Assert.Equal("1", lamp.LegacyDataString);
    }

    [Fact]
    public void AnInteractionAppliesOnlyTheActionsOfItsListAndOnlyToWhatIsInTheRoom()
    {
        using var interactions = new PluginInteractions();
        var gate = FurniGate();
        var lamp = PluginLamp(300, 2, 2, interactions.Add(FurniHookStep.Use));
        var actor = PluginActor(1, 0, 1);
        gate.Answer = _ => FurniAnswer(
            new WiredAction(WiredActionKind.HandItem, actor.VirtualId, 0, 0, 0, 7, ""),
            new WiredAction(WiredActionKind.JoinTeam, actor.VirtualId, 0, 0, 0, (int)Team.Red, ""),
            new WiredAction(WiredActionKind.AddScore, 0, 0, (int)Team.Red, 0, 5, ""),
            new WiredAction(WiredActionKind.HandItem, 99, 0, 0, 0, 8, ""),
            new WiredAction(WiredActionKind.SetState, 0, 999, 0, 0, 0, "gone"),
            new WiredAction(WiredActionKind.SetState, 0, (int)lamp.Id, 0, 0, 0, new string('x', 65)));

        lamp.Interactor.OnTrigger(_client, lamp, 0, true);

        Assert.Equal(7, actor.CarryItemId);
        Assert.Equal(Team.None, actor.Team);
        Assert.Equal("0", lamp.LegacyDataString);
    }

    [Fact]
    public void AnAnswerWithTooManyActionsIsNotAppliedAtAll()
    {
        using var interactions = new PluginInteractions();
        var gate = FurniGate();
        var lamp = PluginLamp(300, 2, 2, interactions.Add(FurniHookStep.Use));
        PluginActor(1, 0, 1);
        gate.Answer = _ => FurniAnswer([.. Enumerable.Repeat(new WiredAction(WiredActionKind.SetState, 0, (int)lamp.Id, 0, 0, 0, "on"), WiredLimits.MostActions + 1)]);

        lamp.Interactor.OnTrigger(_client, lamp, 0, true);

        Assert.Equal("0", lamp.LegacyDataString);
    }

    [Fact]
    public void ASetStateOfAPluginInteractionLeavesTheTextOfATrophyAlone()
    {
        using var interactions = new PluginInteractions();
        var gate = FurniGate();
        var lamp = PluginLamp(301, 2, 2, interactions.Add(FurniHookStep.Use));
        var trophy = Trophy(300, 1, 2);
        PluginActor(1, 0, 1);
        gate.Answer = _ => FurniAnswer(new WiredAction(WiredActionKind.SetState, 0, (int)trophy.Id, 0, 0, 0, "1"));

        lamp.Interactor.OnTrigger(_client, lamp, 0, true);

        Assert.Single(gate.Asked);
        Assert.Equal(TrophyText, trophy.LegacyDataString);
    }

    [Fact]
    public void ASetStateOfAPluginInteractionGivesAFurniOfAnotherPluginOnlyAStateItHas()
    {
        using var interactions = new PluginInteractions();
        var gate = FurniGate();
        var lamp = PluginLamp(301, 2, 2, interactions.Add(FurniHookStep.Use));
        var foreign = $"{ForeignPlugin}_lamp";
        PluginFurni.Add(new PluginInteraction(foreign, ForeignPlugin, FurniHookStep.None));

        try {
            var other = PluginLamp(302, 1, 2, foreign);
            PluginActor(1, 0, 1);
            gate.Answer = _ => FurniAnswer(new WiredAction(WiredActionKind.SetState, 0, (int)other.Id, 0, 0, 0, "on"),
                new WiredAction(WiredActionKind.SetState, 0, (int)lamp.Id, 0, 0, 0, "on"));

            lamp.Interactor.OnTrigger(_client, lamp, 0, true);

            Assert.Equal(("0", "on"), (other.LegacyDataString, lamp.LegacyDataString));
        }
        finally {
            PluginFurni.Remove(foreign);
        }
    }

    [Fact]
    public void WalkingOnAndOffAPluginFurniAsksThePlugin()
    {
        using var interactions = new PluginInteractions();
        var gate = FurniGate();
        var lamp = PluginLamp(300, 1, 1, interactions.Add(FurniHookStep.WalkOn | FurniHookStep.WalkOff));
        var actor = PluginActor(1, 1, 0);
        gate.Answer = request => FurniAnswer(new WiredAction(WiredActionKind.HandItem, actor.VirtualId, 0, 0, 0, request.Step == FurniHookStep.WalkOn ? 11 : 12, ""));

        actor.MoveTo(1, 1);
        WalkTicks(() => (actor.X, actor.Y) == (1, 1) && !actor.IsWalking);
        Assert.Equal(11, actor.CarryItemId);

        actor.MoveTo(1, 2);
        WalkTicks(() => (actor.X, actor.Y) == (1, 2) && !actor.IsWalking);

        Assert.Equal(12, actor.CarryItemId);
        Assert.Equal([FurniHookStep.WalkOn, FurniHookStep.WalkOff], gate.Asked.Select(question => question.Request.Step));
        Assert.All(gate.Asked, question => Assert.Equal((int)lamp.Id, question.Request.Furni.Id));
    }

    [Fact]
    public void AWiredMoveOnAndOffAPluginFurniAsksThePlugin()
    {
        using var interactions = new PluginInteractions();
        var gate = FurniGate();
        var lamp = PluginLamp(300, 1, 1, interactions.Add(FurniHookStep.WalkOn | FurniHookStep.WalkOff));
        var actor = PluginActor(1, 0, 1);

        _room.GetWired().DispatchWalkTransition(actor, [], [lamp]);
        _room.GetWired().DispatchWalkTransition(actor, [lamp], []);

        Assert.Equal([FurniHookStep.WalkOn, FurniHookStep.WalkOff], gate.Asked.Select(question => question.Request.Step));
        Assert.All(gate.Asked, question => Assert.Equal(actor.VirtualId, Assert.Single(question.Request.Avatar).Id));
    }

    [Fact]
    public void AMoveByAPlayerAsksThePluginWithWhereTheFurniWas()
    {
        using var interactions = new PluginInteractions();
        var gate = FurniGate();
        var lamp = PluginLamp(300, 1, 1, interactions.Add(FurniHookStep.All));

        PlacementService(() => { }).Move(_room, _client, lamp.Id, 2, 3, 0);

        Assert.Equal((2, 3), (lamp.GetX, lamp.GetY));
        var asked = Assert.Single(gate.Asked).Request;
        Assert.Equal((FurniHookStep.Move, 1, 1, 0, 2, 3, 7), (asked.Step, asked.FromX, asked.FromY, asked.FromRotation, asked.Furni.X, asked.Furni.Y, asked.PlayerId));
    }

    [Fact]
    public async Task APlacementByAPlayerAsksThePlugin()
    {
        using var interactions = new PluginInteractions();
        var gate = FurniGate();
        var name = interactions.Add(FurniHookStep.All);
        var definition = Furni(30, InteractionType.None, WiredBoxType.None).Definition;
        definition.InteractionName = name;
        Inventory(new InventoryItem { Id = 30, Definition = definition });

        await PlaceObject().Parse(_room, _client, ClientPacket("30 1 1 0"));

        Assert.NotNull(_room.GetRoomItemHandler().GetItem(30));
        var asked = Assert.Single(gate.Asked).Request;
        Assert.Equal((FurniHookStep.Place, 30, 7), (asked.Step, asked.Furni.Id, asked.PlayerId));
    }

    [Fact]
    public void AWallFurniOfAPluginCanChangeItselfWhenPlacedAndItsPluginIsAskedWhenItMoves()
    {
        Viewer();
        using var interactions = new PluginInteractions();
        var gate = FurniGate();
        var poster = Furni(31, InteractionType.None, WiredBoxType.None, ItemType.Wall);
        poster.Definition.InteractionName = interactions.Add(FurniHookStep.All);
        poster.Definition.Modes = 2;
        poster.ExtraData = new LegacyDataFormat { Data = "0" };
        poster.WallCoordinates = ":w=1,1 l=0,0 l";
        gate.Answer = request => request.Step == FurniHookStep.Place ? FurniAnswer(new WiredAction(WiredActionKind.SetState, 0, 31, 0, 0, 0, "1")) : FurniAnswer();

        Assert.True(_room.GetRoomItemHandler().SetWallItem(_client, poster));
        PlacementService(() => { }).MoveWall(_room, _client, 31, ":w=2,2 l=1,1 r");

        Assert.Equal("1", poster.LegacyDataString);
        Assert.Equal([FurniHookStep.Place, FurniHookStep.Move], gate.Asked.Select(question => question.Request.Step));
    }

    [Fact]
    public void AMoveWithoutAPlayerDoesNotAskThePlugin()
    {
        using var interactions = new PluginInteractions();
        var gate = FurniGate();
        var lamp = PluginLamp(300, 1, 1, interactions.Add(FurniHookStep.All));

        Assert.True(WiredRoomOperations.MoveItem(_room, lamp, 2, 1));

        Assert.Equal(2, lamp.GetX);
        Assert.Empty(gate.Asked);
    }

    private RecordingFurniGate FurniGate()
    {
        var gate = new RecordingFurniGate();
        _room.GetWired().PluginGate = gate;

        return gate;
    }

    /// <summary>A walkable furni with two states, whose interaction name is the given one.</summary>
    private Item PluginLamp(uint id, int x, int y, string interaction)
    {
        var lamp = Furni(id, InteractionType.None, WiredBoxType.None);
        lamp.Definition.InteractionName = interaction;
        lamp.Definition.Modes = 2;
        lamp.Definition.Walkable = true;
        lamp.Definition.Height = 0;
        lamp.Definition.Width = lamp.Definition.Length = 1;
        lamp.ExtraData = new LegacyDataFormat { Data = "0" };
        Assert.True(_room.GetRoomItemHandler().SetFloorItem(null!, lamp, x, y, 0, true, false, false));

        return lamp;
    }

    private void WalkTicks(Func<bool> arrived)
    {
        for (var tick = 0; tick < 25 && !arrived(); tick++) {
            ExecutorTick();
        }

        Assert.True(arrived(), "The avatar did not arrive.");
    }

    private static (PluginHookOutcome, WiredHookAnswer) FurniAnswer(params WiredAction[] actions) => (PluginHookOutcome.Answered, new([], actions));

    /// <summary>Stands for the plugin layer. It records each question about an interaction and answers as the test says.</summary>
    private sealed class RecordingFurniGate : IPluginHookGate
    {
        public Func<FurniHookRequest, (PluginHookOutcome Outcome, WiredHookAnswer Answer)> Answer { get; set; } = _ => (PluginHookOutcome.Answered, new([], []));

        public ConcurrentQueue<(string Interaction, FurniHookRequest Request)> Asked { get; } = new();

        public PluginHookOutcome Ask(Room room, WiredPluginDefinition box, in WiredHookRequest request, out WiredHookAnswer answer)
        {
            answer = default;

            return PluginHookOutcome.NotRunning;
        }

        public PluginHookOutcome Ask(Room room, PluginInteraction interaction, in FurniHookRequest request, out WiredHookAnswer answer)
        {
            Asked.Enqueue((interaction.Name, request));
            (var outcome, answer) = Answer(request);

            return outcome;
        }
    }

    /// <summary>Plugin interactions in the furni table of plugins for one test. They are removed again at the end.</summary>
    private sealed class PluginInteractions : IDisposable
    {
        private static int _next;
        private readonly List<string> _names = [];

        public string Add(FurniHookStep steps)
        {
            var name = $"tfurni_lamp{Interlocked.Increment(ref _next)}";
            PluginFurni.Add(new PluginInteraction(name, "tfurni", steps));
            _names.Add(name);

            return name;
        }

        public void Dispose()
        {
            foreach (var name in _names) {
                PluginFurni.Remove(name);
            }
        }
    }
}
