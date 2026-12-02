using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Reflection;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.Plugins;
using Plus.HabboHotel.Items.Wired;
using Plus.HabboHotel.Items.Wired.Configuration;
using Plus.HabboHotel.Items.Wired.Plugins;
using Plus.HabboHotel.Items.Wired.Runtime;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.Games.Teams;
using Plus.HabboHotel.Users;
using Plus.Plugin.Protocol;
using Xunit;

namespace Plus.Tests;

// Wired boxes of plugins in a room, with a stand-in for the plugin layer that records each question and answers as the test says.
public partial class PlacedFurniRoomTests
{
    private const uint PluginStackX = 3, PluginStackY = 3;

    [Fact]
    public void APluginEffectMovesTheActorWithTheMoveOfTheBuiltInBox()
    {
        using var boxes = new PluginBoxes();
        var gate = PluginGate();
        var actor = PluginActor(1, 0, 1);
        var trigger = boxes.Add(WiredBoxCategory.Trigger);
        var effect = boxes.Add(WiredBoxCategory.Action);
        PlaceBox(200, trigger, [0]);
        PlaceBox(201, effect, [2, 1]);
        gate.Answer = (box, _) => box.Name == effect ? Moves(actor.VirtualId, 2, 1) : Passes(1);

        Assert.True(_room.GetWired().FirePluginTrigger(trigger, actor, null, 0));
        RunWired();

        Assert.Equal((2, 1), (actor.X, actor.Y));
        var asked = Assert.Single(gate.Asked, question => question.Box == effect);
        Assert.Equal([2, 1], asked.Request.Numbers);
        Assert.Equal(actor.VirtualId, Assert.Single(asked.Request.Actors).Id);
    }

    [Theory]
    [InlineData(1, 2, 1)]
    [InlineData(0, 0, 3)]
    public void AConditionThatPassesRunsTheActionsAndOneThatFailsRunsTheElseActions(int passes, int x, int y)
    {
        using var boxes = new PluginBoxes();
        var gate = PluginGate();
        var actor = PluginActor(1, 0, 1);
        var (trigger, condition, effect, otherwise) = ConditionStack(boxes);
        gate.Answer = (box, _) => box.Name == condition ? Passes((byte)passes)
            : box.Name == effect ? Moves(actor.VirtualId, 2, 1) : Moves(actor.VirtualId, 0, 3);

        Assert.True(_room.GetWired().FirePluginTrigger(trigger, actor, null, 0));
        RunWired();

        Assert.Equal((x, y), (actor.X, actor.Y));
        Assert.Single(gate.Asked, question => question.Box == (passes == 1 ? effect : otherwise));
    }

    [Theory]
    [InlineData((int)PluginHookOutcome.NoAnswer)]
    [InlineData((int)PluginHookOutcome.NotRunning)]
    public void ASkippedConditionEndsTheFiringWithoutActionsOrElseActions(int given)
    {
        var outcome = (PluginHookOutcome)given;
        using var boxes = new PluginBoxes();
        var gate = PluginGate();
        var actor = PluginActor(1, 0, 1);
        var (trigger, condition, effect, otherwise) = ConditionStack(boxes);
        gate.Answer = (box, _) => box.Name == condition ? (outcome, default) : Moves(actor.VirtualId, 2, 1);

        Assert.True(_room.GetWired().FirePluginTrigger(trigger, actor, null, 0));
        RunWired();

        Assert.Equal((0, 1), (actor.X, actor.Y));
        Assert.DoesNotContain(gate.Asked, question => question.Box == effect || question.Box == otherwise);
    }

    [Fact]
    public void ABoxWhosePluginIsOffDoesNothingAndKeepsItsSettings()
    {
        using var boxes = new PluginBoxes();
        var gate = PluginGate();
        var actor = PluginActor(1, 0, 1);
        var trigger = boxes.Add(WiredBoxCategory.Trigger);
        var effect = boxes.Add(WiredBoxCategory.Action);
        PlaceBox(200, trigger, [0]);
        var box = PlaceBox(201, effect, [2, 1]);
        var settings = box.Configuration;
        gate.Answer = (asked, _) => asked.Name == effect ? (PluginHookOutcome.NotRunning, default) : Passes(1);

        Assert.True(_room.GetWired().FirePluginTrigger(trigger, actor, null, 0));
        RunWired();

        Assert.Equal((0, 1), (actor.X, actor.Y));
        Assert.Same(settings, box.Configuration);
        Assert.Equal([2, 1], box.Configuration.IntParams.ToArray());
        Assert.True(WiredBoxRegistry.TryGetPlugin(effect, out _));
        Assert.True(WiredNativeEditorProjection.TryProject(box.Item, box.Descriptor, box.Configuration, out var native));
        Assert.Equal([2, 1], native.OwnedIntParams.ToArray());
    }

    [Fact]
    public void ARoomWithoutAPluginTriggerOfThatNameDropsTheEventBeforeItIsBuilt()
    {
        using var boxes = new PluginBoxes();
        PluginGate();
        var actor = PluginActor(1, 0, 1);
        var trigger = boxes.Add(WiredBoxCategory.Trigger);
        var other = boxes.Add(WiredBoxCategory.Trigger);

        Assert.False(_room.GetWired().FirePluginTrigger(trigger, actor, null, 0));

        PlaceBox(200, trigger, [0]);

        Assert.False(_room.GetWired().FirePluginTrigger(other, actor, null, 0));
        Assert.True(_room.GetWired().FirePluginTrigger(trigger, actor, null, 0));
        Assert.True(_room.GetWired().TryRemove(200));
        Assert.False(_room.GetWired().FirePluginTrigger(trigger, actor, null, 0));
    }

    [Fact]
    public void ATriggerWithAMatchSlotRunsOnlyForItsKeyAndNeverAsksThePlugin()
    {
        using var boxes = new PluginBoxes();
        var gate = PluginGate();
        var actor = PluginActor(1, 0, 1);
        var trigger = boxes.Add(WiredBoxCategory.Trigger, definition => definition with { MatchSlot = 0 });
        var effect = boxes.Add(WiredBoxCategory.Action);
        PlaceBox(200, trigger, [5]);
        PlaceBox(201, effect, [2, 1]);
        gate.Answer = (_, _) => Moves(actor.VirtualId, 2, 1);

        _room.GetWired().FirePluginTrigger(trigger, actor, null, 4);
        RunWired();
        Assert.Empty(gate.Asked);

        _room.GetWired().FirePluginTrigger(trigger, actor, null, 5);
        RunWired();
        Assert.Equal((2, 1), (actor.X, actor.Y));
        Assert.DoesNotContain(gate.Asked, question => question.Box == trigger);
    }

    [Fact]
    public void AnActionMayNameOnlyAvatarsAndFurniThatAreInTheRoomNow()
    {
        using var boxes = new PluginBoxes();
        var gate = PluginGate();
        var actor = PluginActor(1, 0, 1);
        var lamp = Lamp(300, 1, 2);
        var (trigger, effect) = EffectStack(boxes);
        gate.Answer = (box, _) => box.Name != effect ? Passes(1) : Actions(
            new(WiredActionKind.MoveAvatar, 99, 0, 2, 2, 0, ""),
            new(WiredActionKind.SetState, 0, 999, 0, 0, 0, "7"),
            new(WiredActionKind.Teleport, actor.VirtualId, 999, 0, 0, 0, ""),
            new(WiredActionKind.MoveAvatar, actor.VirtualId, 0, 50, 50, 0, ""),
            new(WiredActionKind.Whisper, actor.VirtualId, 0, 0, 0, 0, new string('a', WiredLimits.LongestText + 1)),
            new(WiredActionKind.SetState, 0, (int)lamp.Id, 0, 0, 0, new string('s', WiredLimits.LongestState + 1)),
            new(WiredActionKind.JoinTeam, actor.VirtualId, 0, 0, 0, 5, ""),
            new(WiredActionKind.SetState, 0, (int)lamp.Id, 0, 0, 0, "1"));

        _room.GetWired().FirePluginTrigger(trigger, actor, null, 0);
        RunWired();

        Assert.Equal((0, 1), (actor.X, actor.Y));
        Assert.Equal(Team.None, actor.Team);
        Assert.Equal("1", lamp.LegacyDataString);
    }

    [Fact]
    public void AnAnswerWithMoreThanTheMostActionsIsNotAppliedAtAll()
    {
        using var boxes = new PluginBoxes();
        var gate = PluginGate();
        var actor = PluginActor(1, 0, 1);
        var lamp = Lamp(300, 1, 2);
        var (trigger, effect) = EffectStack(boxes);
        var many = Enumerable.Repeat(new WiredAction(WiredActionKind.SetState, 0, (int)lamp.Id, 0, 0, 0, "1"), WiredLimits.MostActions + 1).ToArray();
        gate.Answer = (box, _) => box.Name != effect ? Passes(1) : Actions(many);

        _room.GetWired().FirePluginTrigger(trigger, actor, null, 0);
        RunWired();

        Assert.NotEqual("1", lamp.LegacyDataString);

        gate.Answer = (box, _) => box.Name != effect ? Passes(1) : Actions(many[..WiredLimits.MostActions]);
        _room.GetWired().FirePluginTrigger(trigger, actor, null, 0);
        RunWired();

        Assert.Equal("1", lamp.LegacyDataString);
    }

    [Fact]
    public void ActionsOnTheActorUseTheEngineFunctionsOfTheBuiltInBoxes()
    {
        using var boxes = new PluginBoxes();
        var gate = PluginGate();
        var actor = PluginActor(1, 0, 1);
        var (trigger, effect) = EffectStack(boxes);
        gate.Answer = (box, _) => box.Name != effect ? Passes(1) : Actions(
            new(WiredActionKind.JoinTeam, actor.VirtualId, 0, 0, 0, (int)Team.Red, ""),
            new(WiredActionKind.HandItem, actor.VirtualId, 0, 0, 0, 7, ""));

        _room.GetWired().FirePluginTrigger(trigger, actor, null, 0);
        RunWired();

        Assert.Equal(Team.Red, actor.Team);
        Assert.Equal(7, actor.CarryItemId);

        gate.Answer = (box, _) => box.Name != effect ? Passes(1) : Actions(new WiredAction(WiredActionKind.LeaveTeam, actor.VirtualId, 0, 0, 0, 0, ""));
        _room.GetWired().FirePluginTrigger(trigger, actor, null, 0);
        RunWired();

        Assert.Equal(Team.None, actor.Team);
    }

    [Fact]
    public void AFireTriggerActionRunsTheNamedTriggerOfTheSamePluginOnly()
    {
        using var boxes = new PluginBoxes();
        var gate = PluginGate();
        var actor = PluginActor(1, 0, 1);
        var (trigger, effect) = EffectStack(boxes);
        var second = boxes.Add(WiredBoxCategory.Trigger, definition => definition with { MatchSlot = 0 });
        var move = boxes.Add(WiredBoxCategory.Action);
        PlaceBox(210, second, [9], x: 2, y: 3);
        PlaceBox(211, move, [2, 1], x: 2, y: 3);
        var foreign = $"{ForeignPlugin}_box";
        gate.Answer = (box, _) => box.Name == effect
            ? Actions(new(WiredActionKind.FireTrigger, actor.VirtualId, 0, 0, 0, 9, foreign), new(WiredActionKind.FireTrigger, actor.VirtualId, 0, 0, 0, 9, second))
            : box.Name == move ? Moves(actor.VirtualId, 2, 1) : Passes(1);

        _room.GetWired().FirePluginTrigger(trigger, actor, null, 0);
        RunWired();
        RunWired();

        Assert.Equal((2, 1), (actor.X, actor.Y));
        Assert.Single(gate.Asked, question => question.Box == move && question.Request.PluginTrigger == second && question.Request.Key == 9);
    }

    [Fact]
    public void ACollisionActionRaisesTheCollisionTriggerOfTheHotel()
    {
        using var boxes = new PluginBoxes();
        var gate = PluginGate();
        var actor = PluginActor(1, 0, 1);
        var lamp = Lamp(300, 1, 2);
        var (trigger, effect) = EffectStack(boxes);
        var collisionTrigger = WiredBox(220, "wf_trg_collision", 2, 3);
        Assert.True(_room.GetWired().AddBox(collisionTrigger));
        var after = boxes.Add(WiredBoxCategory.Action);
        PlaceBox(221, after, [0, 0], x: 2, y: 3);
        gate.Answer = (box, _) => box.Name == effect
            ? Actions(new WiredAction(WiredActionKind.Collision, actor.VirtualId, (int)lamp.Id, 0, 0, 0, ""))
            : Passes(1);

        _room.GetWired().FirePluginTrigger(trigger, actor, null, 0);
        RunWired();
        RunWired();

        var asked = Assert.Single(gate.Asked, question => question.Box == after);
        Assert.Equal(Plus.Plugin.WiredEventKinds.Collision, asked.Request.EventKind);
    }

    [Fact]
    public void TheQuestionCarriesTheSettingsAndOnlyThePartsTheBoxAskedFor()
    {
        using var boxes = new PluginBoxes();
        var gate = PluginGate();
        var actor = PluginActor(1, 0, 1);
        var lamp = Lamp(300, 1, 2);
        var trigger = boxes.Add(WiredBoxCategory.Trigger);
        var bare = boxes.Add(WiredBoxCategory.Action, definition => definition with { Needs = WiredNeeds.None, Fields = PickerFields });
        var full = boxes.Add(WiredBoxCategory.Action, definition => definition with
        {
            Needs = WiredNeeds.Actor | WiredNeeds.PickedFurni | WiredNeeds.AvatarsNearPicked | WiredNeeds.Teams,
            Fields = PickerFields,
        });
        PlaceBox(200, trigger, [0]);
        PlaceBox(201, bare, [3], picks: [lamp.Id], text: "hi");
        PlaceBox(202, full, [3], picks: [lamp.Id], text: "hi");
        gate.Answer = (_, _) => Passes(1);

        _room.GetWired().FirePluginTrigger(trigger, actor, null, 4);
        RunWired();

        var plain = Assert.Single(gate.Asked, question => question.Box == bare).Request;
        Assert.Equal([3], plain.Numbers);
        Assert.Equal([(int)lamp.Id], plain.FurniIds);
        Assert.Equal(("hi", trigger, 4), (plain.Text, plain.PluginTrigger, plain.Key));
        Assert.Equal((int)RoomId, plain.RoomId);
        Assert.Empty(plain.Actors);
        Assert.Empty(plain.Picked);
        Assert.Empty(plain.Avatars);
        Assert.Empty(plain.Teams);

        var rich = Assert.Single(gate.Asked, question => question.Box == full).Request;
        Assert.Equal(actor.VirtualId, Assert.Single(rich.Actors).Id);
        Assert.Equal((int)lamp.Id, Assert.Single(rich.Picked).Id);
        Assert.Equal(actor.VirtualId, Assert.Single(rich.Avatars).Id);
        Assert.Equal(4, rich.Teams.Length);
    }

    // A furni of length 1 stands on (1,2). A furni of length 2 stands on (1,1) and (1,2), and (1,1) is its own tile.
    [Theory]
    [InlineData((int)WiredNeeds.AvatarsOnPicked, 1, 1, 2)]
    [InlineData((int)WiredNeeds.AvatarsNearPicked, 1, 1, 2)]
    [InlineData((int)WiredNeeds.AvatarsNearPicked, 1, 2, 2)]
    [InlineData((int)WiredNeeds.AvatarsOnPicked, 2, 1, 1)]
    [InlineData((int)WiredNeeds.AvatarsOnPicked, 2, 1, 2)]
    public void AnAvatarOnOrNextToAPickedFurniComesInTheQuestion(int needs, int length, int actorX, int actorY)
    {
        var (actor, avatars) = AvatarsAtPicked((WiredNeeds)needs, length, actorX, actorY);

        Assert.Equal([actor.VirtualId], avatars);
    }

    [Fact]
    public void AnAvatarTwoTilesAwayFromAPickedFurniIsNotNearIt()
    {
        var (_, avatars) = AvatarsAtPicked(WiredNeeds.AvatarsNearPicked, 1, 3, 2);

        Assert.Empty(avatars);
    }

    [Fact]
    public void TheAvatarsOfTheRoomAreEveryAvatarAlsoFarFromThePickedFurni()
    {
        var other = PluginActor(2, 0, 3);
        var (actor, avatars) = AvatarsAtPicked(WiredNeeds.RoomAvatars, 1, 3, 2);

        Assert.Equal([actor.VirtualId, other.VirtualId], avatars);
    }

    private (RoomUser Actor, int[] Avatars) AvatarsAtPicked(WiredNeeds needs, int length, int actorX, int actorY)
    {
        using var boxes = new PluginBoxes();
        var gate = PluginGate();
        var picked = Furni(300, InteractionType.None, WiredBoxType.None);
        picked.Definition.Walkable = true;
        picked.Definition.Height = 0;
        picked.Definition.Width = 1;
        picked.Definition.Length = length;
        Assert.True(_room.GetRoomItemHandler().SetFloorItem(null!, picked, 1, length == 1 ? 2 : 1, 0, true, false, false));
        var actor = PluginActor(1, actorX, actorY);
        var trigger = boxes.Add(WiredBoxCategory.Trigger);
        var effect = boxes.Add(WiredBoxCategory.Action, definition => definition with { Needs = needs, Fields = PickerFields });
        PlaceBox(200, trigger, [0]);
        PlaceBox(201, effect, [3], picks: [picked.Id]);
        gate.Answer = (_, _) => Passes(1);
        Assert.Contains(actor, _room.GetGameMap().GetRoomUsers(new(actorX, actorY)));

        Assert.True(_room.GetWired().FirePluginTrigger(trigger, actor, null, 0));
        RunWired();

        return (actor, [.. Assert.Single(gate.Asked, question => question.Box == effect).Request.Avatars.Select(avatar => avatar.Id)]);
    }

    [Fact]
    public void ABoxThatTakesItsAvatarsFromASelectorGetsNoAvatarWithoutASelector() => Assert.Empty(ActorsWithAvatarSource(WiredSources.Selector));

    [Fact]
    public void ABoxThatTakesTheAvatarOfTheEventGetsIt() => Assert.Single(ActorsWithAvatarSource(WiredSources.Trigger));

    private WiredAvatar[] ActorsWithAvatarSource(int source)
    {
        using var boxes = new PluginBoxes();
        var gate = PluginGate();
        var actor = PluginActor(1, 0, 1);
        var trigger = boxes.Add(WiredBoxCategory.Trigger);
        var effect = boxes.Add(WiredBoxCategory.Action, definition => definition with
        {
            Needs = WiredNeeds.Actor,
            Fields = [new(WiredFieldKind.Number, "N", 0, 0, 9, 0), new(WiredFieldKind.AvatarSource, "Who")],
        });
        PlaceBox(200, trigger, [0]);
        var box = WiredBox(201, effect, (int)PluginStackX, (int)PluginStackY);
        var native = WiredNativeEditorProjection.DefaultNative(box.Descriptor) with { OwnedIntParams = [3], UserSourceTypes = [source] };
        Assert.True(WiredNativeEditorProjection.TryCompile(box.Item.Id, box.Descriptor, native, out var runtime), "The box did not compile.");
        Assert.Equal(source, runtime.UserSources["users"]);
        box.ApplyConfiguration(runtime);
        Assert.True(_room.GetWired().AddBox(box));
        gate.Answer = (_, _) => Passes(1);

        Assert.True(_room.GetWired().FirePluginTrigger(trigger, actor, null, 0));
        RunWired();

        return Assert.Single(gate.Asked, question => question.Box == effect).Request.Actors;
    }

    private const string TrophyText = "Frank\t1-1-2026\tBest builder of the year";

    [Fact]
    public void ASetStateOfAPluginEffectLeavesTheTextOfATrophyAlone()
    {
        using var boxes = new PluginBoxes();
        var gate = PluginGate();
        var actor = PluginActor(1, 0, 1);
        var trophy = Trophy(300, 1, 2);
        var (trigger, effect) = EffectStack(boxes);
        gate.Answer = (box, _) => box.Name != effect ? Passes(1) : Actions(new WiredAction(WiredActionKind.SetState, 0, (int)trophy.Id, 0, 0, 0, "1"));

        Assert.True(_room.GetWired().FirePluginTrigger(trigger, actor, null, 0));
        RunWired();

        Assert.Equal(TrophyText, trophy.LegacyDataString);
    }

    [Theory]
    [InlineData("2")]
    [InlineData("on")]
    [InlineData("-1")]
    public void ASetStateOfAPluginEffectGivesAFurniOfTheHotelOnlyAStateItHas(string state)
    {
        using var boxes = new PluginBoxes();
        var gate = PluginGate();
        var actor = PluginActor(1, 0, 1);
        var lamp = Lamp(300, 1, 2);
        var (trigger, effect) = EffectStack(boxes);
        gate.Answer = (box, _) => box.Name != effect ? Passes(1) : Actions(new WiredAction(WiredActionKind.SetState, 0, (int)lamp.Id, 0, 0, 0, state));

        Assert.True(_room.GetWired().FirePluginTrigger(trigger, actor, null, 0));
        RunWired();

        Assert.Equal("0", lamp.LegacyDataString);
    }

    [Fact]
    public void ASetStateOfAPluginEffectWritesAnyTextIntoAFurniOfItsOwnPlugin()
    {
        using var boxes = new PluginBoxes();
        var gate = PluginGate();
        var actor = PluginActor(1, 0, 1);
        var name = $"{PluginBoxes.PluginId}_lamp";
        PluginFurni.Add(new PluginInteraction(name, PluginBoxes.PluginId, FurniHookStep.None));

        try {
            var lamp = Lamp(300, 1, 2);
            lamp.Definition.InteractionName = name;
            var (trigger, effect) = EffectStack(boxes);
            gate.Answer = (box, _) => box.Name != effect ? Passes(1) : Actions(new WiredAction(WiredActionKind.SetState, 0, (int)lamp.Id, 0, 0, 0, "red|7"));

            Assert.True(_room.GetWired().FirePluginTrigger(trigger, actor, null, 0));
            RunWired();

            Assert.Equal("red|7", lamp.LegacyDataString);
        }
        finally {
            PluginFurni.Remove(name);
        }
    }

    // The Toggle State box of the hotel changes the lamp with two states and leaves the trophy alone, in the same room and stack.
    [Fact]
    public void TheToggleStateOfTheHotelLeavesTheTextOfATrophyAlone()
    {
        using var boxes = new PluginBoxes();
        PluginGate();
        var actor = PluginActor(1, 0, 1);
        var trophy = Trophy(300, 1, 2);
        var lamp = Lamp(302, 2, 2);
        var trigger = boxes.Add(WiredBoxCategory.Trigger);
        PlaceBox(200, trigger, [0]);
        var toggle = WiredBox(201, "wf_act_toggle_state", (int)PluginStackX, (int)PluginStackY);
        var native = WiredNativeEditorProjection.DefaultNative(toggle.Descriptor) with
        {
            PrimaryItems = [new WiredNativeItemReference(trophy.Id, false), new WiredNativeItemReference(lamp.Id, false)],
        };
        Assert.True(WiredNativeEditorProjection.TryCompile(toggle.Item.Id, toggle.Descriptor, native, out var runtime), "Toggle State did not compile.");
        toggle.ApplyConfiguration(runtime);
        Assert.True(_room.GetWired().AddBox(toggle));

        Assert.True(_room.GetWired().FirePluginTrigger(trigger, actor, null, 0));
        RunWired();

        Assert.Equal("1", lamp.LegacyDataString);
        Assert.Equal(TrophyText, trophy.LegacyDataString);
    }

    private Item Trophy(uint id, int x, int y)
    {
        var trophy = Furni(id, InteractionType.Trophy, WiredBoxType.None);
        trophy.Definition.Walkable = true;
        trophy.Definition.Width = trophy.Definition.Length = 1;
        trophy.Definition.Modes = 1;
        trophy.ExtraData = new Plus.HabboHotel.Items.DataFormat.LegacyDataFormat { Data = TrophyText };
        Assert.True(_room.GetRoomItemHandler().SetFloorItem(null!, trophy, x, y, 0, true, false, false));

        return trophy;
    }

    [Fact]
    public void ThePluginGetsTheFixedNameOfTheEventKind()
    {
        using var boxes = new PluginBoxes();
        var gate = PluginGate();
        var actor = PluginActor(1, 0, 1);
        var (trigger, effect) = EffectStack(boxes);
        gate.Answer = (_, _) => Passes(1);

        Assert.True(_room.GetWired().FirePluginTrigger(trigger, actor, null, 0));
        RunWired();

        Assert.Equal(Plus.Plugin.WiredEventKinds.PluginTrigger, Assert.Single(gate.Asked, question => question.Box == effect).Request.EventKind);
    }

    [Fact]
    public void EveryEventKindHasItsOwnNameFromTheNamesOfTheSdk()
    {
        var promised = typeof(Plus.Plugin.WiredEventKinds).GetFields().Select(field => (string)field.GetRawConstantValue()!).ToHashSet();
        var names = Enum.GetValues<WiredEventKind>().Select(WiredEventNames.Of).ToList();

        Assert.Equal(names.Count, names.Distinct().Count());
        Assert.Equal(promised.Order(), names.Order());
        Assert.Equal("walks_on_furni", WiredEventNames.Of(WiredEventKind.WalkOn));
    }

    [Fact]
    public void ThePluginTeamsAreTheTeamsThatTheBuiltInTeamConditionsRead()
    {
        using var boxes = new PluginBoxes();
        var gate = PluginGate();
        var actor = PluginActor(1, 0, 1);
        actor.Team = Team.Blue;
        var trigger = boxes.Add(WiredBoxCategory.Trigger);
        var effect = boxes.Add(WiredBoxCategory.Action, definition => definition with { Needs = WiredNeeds.Teams });
        PlaceBox(200, trigger, [0]);
        PlaceBox(201, effect, [0, 0]);
        gate.Answer = (_, _) => Passes(1);

        _room.GetWired().FirePluginTrigger(trigger, actor, null, 0);
        RunWired();

        var teams = Assert.Single(gate.Asked, question => question.Box == effect).Request.Teams;
        Assert.Equal([actor.VirtualId], teams.Single(team => team.Team == (byte)Team.Blue).Members);
        Assert.All(teams.Where(team => team.Team != (byte)Team.Blue), team => Assert.Empty(team.Members));
    }

    [Fact]
    public void AConditionAskedAboutSeveralAvatarsSendsOneQuestionAndOnePassIsEnough()
    {
        using var boxes = new PluginBoxes();
        var gate = PluginGate();
        var first = PluginActor(1, 0, 1);
        var second = PluginActor(2, 0, 2);
        var repeat = WiredBox(230, "wf_trg_periodically", 3, 3);
        Assert.True(_room.GetWired().AddBox(repeat));
        var condition = boxes.Add(WiredBoxCategory.Condition);
        var effect = boxes.Add(WiredBoxCategory.Action);
        PlaceBox(231, condition, [1]);
        PlaceBox(232, effect, [0, 0]);
        gate.Answer = (box, request) => box.Name == condition ? Passes(0, 1) : Passes(1);

        _room.GetWired().RunPeriodicStack(repeat, [[first], [second]]);
        RunWired();

        var asked = Assert.Single(gate.Asked, question => question.Box == condition);
        Assert.Equal([first.VirtualId, second.VirtualId], asked.Request.Actors.Select(avatar => avatar.Id));
        Assert.Single(gate.Asked, question => question.Box == effect);
    }

    [Fact]
    public void PluginEventsAreTheLastEventKindAndNoBuiltInTriggerListensToThem()
    {
        Assert.Equal(WiredEventKind.Plugin, Enum.GetValues<WiredEventKind>().Max());
        Assert.Equal(29, (int)WiredEventKind.ContextMenu);
        Assert.DoesNotContain(WiredEventKind.Plugin, Plus.HabboHotel.Items.Wired.Modern.Triggers.WiredTriggerConfiguration.Events.Values);
    }

    [Fact]
    public void ABoxNameThatAPluginAddsLaterBecomesAWiredBoxOnceInARoomThatRuns()
    {
        using var boxes = new PluginBoxes();
        PluginGate();
        var name = boxes.Name();
        var item = Furni(240, InteractionType.None, WiredBoxType.None);
        item.Definition.InteractionName = name;
        item.Definition.ItemName = "plugin_furni";
        Assert.True(_room.GetRoomItemHandler().SetFloorItem(null!, item, 1, 3, 0, true, false, false));
        Assert.Null(_room.GetWired().LoadWiredBox(item));

        boxes.Add(WiredBoxCategory.Action, definition => definition, name);

        Assert.Equal(1, ItemDataManager.RefreshInteractions([item.Definition], [name]));
        Assert.Equal(InteractionType.WiredEffect, item.Definition.InteractionType);
        Assert.Equal(0, ItemDataManager.RefreshInteractions([item.Definition], [name]));

        var loads = new ConcurrentBag<int>();
        Parallel.For(0, 4, _ => loads.Add(_room.GetWired().LoadPluginBoxes([name])));

        Assert.Equal(1, loads.Sum());
        Assert.True(_room.GetWired().TryGet(item.Id, out var loaded));
        Assert.IsType<WiredPluginEffect>(loaded);
    }

    [Fact]
    public void ANewBoxNameLoadsItsBoxesInThePassOfTheRoom()
    {
        using var boxes = new PluginBoxes();
        PluginGate();
        var name = boxes.Name();
        var item = Furni(240, InteractionType.None, WiredBoxType.None);
        item.Definition.InteractionName = name;
        item.Definition.ItemName = "plugin_furni";
        Assert.True(_room.GetRoomItemHandler().SetFloorItem(null!, item, 1, 3, 0, true, false, false));
        boxes.Add(WiredBoxCategory.Action, definition => definition, name);
        Plus.Plugins.IPluginEnvironment bridge = new Plus.Plugins.HotelPluginEnvironment(HotelCommands(),
            Proxy<Plus.HabboHotel.GameClients.IGameClientManager>((_, _) => null), new BridgeValues(), new BridgeValues(),
            Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance)
        {
            Rooms = Proxy<IRoomManager>((method, _) => method == nameof(IRoomManager.GetRooms) ? new List<Room> { _room } : throw new InvalidOperationException(method)),
        };
        Task added;

        Monitor.Enter(_room.NavigationSync);

        try {
            added = Task.Run(() => bridge.WiredBoxesAdded([name]));

            Assert.False(added.Wait(TimeSpan.FromMilliseconds(300)), "The boxes loaded while the room pass held the room.");
            Assert.False(_room.GetWired().TryGet(item.Id, out _));
        }
        finally {
            Monitor.Exit(_room.NavigationSync);
        }

        Assert.True(added.Wait(TimeSpan.FromSeconds(30)));
        Assert.True(_room.GetWired().TryGet(item.Id, out var loaded));
        Assert.IsType<WiredPluginEffect>(loaded);
    }

    private const string ForeignPlugin = "tother";

    private static readonly ImmutableArray<WiredPluginField> PickerFields =
    [
        new(WiredFieldKind.Number, "N", 0, 0, 9, 0), new(WiredFieldKind.FurniPicker, "Furni", Max: 5), new(WiredFieldKind.Text, "Text", Max: 20),
    ];

    private RecordingGate PluginGate()
    {
        var gate = new RecordingGate();
        _room.GetWired().PluginGate = gate;

        return gate;
    }

    private (string Trigger, string Condition, string Effect, string Otherwise) ConditionStack(PluginBoxes boxes)
    {
        var trigger = boxes.Add(WiredBoxCategory.Trigger);
        var condition = boxes.Add(WiredBoxCategory.Condition);
        var effect = boxes.Add(WiredBoxCategory.Action);
        var otherwise = boxes.Add(WiredBoxCategory.Action, definition => definition with { Else = true });
        PlaceBox(200, trigger, [0]);
        PlaceBox(201, condition, [1]);
        PlaceBox(202, effect, [2, 1]);
        PlaceBox(203, otherwise, [0, 3]);

        return (trigger, condition, effect, otherwise);
    }

    private (string Trigger, string Effect) EffectStack(PluginBoxes boxes)
    {
        var trigger = boxes.Add(WiredBoxCategory.Trigger);
        var effect = boxes.Add(WiredBoxCategory.Action);
        PlaceBox(200, trigger, [0]);
        PlaceBox(201, effect, [0, 0]);

        return (trigger, effect);
    }

    private IWiredConfiguredItem PlaceBox(uint id, string name, int[] ints, uint[]? picks = null, string text = "", int x = (int)PluginStackX, int y = (int)PluginStackY)
    {
        var box = WiredBox(id, name, x, y);
        var native = WiredNativeEditorProjection.DefaultNative(box.Descriptor) with
        {
            OwnedIntParams = [.. ints],
            Text = text,
            PrimaryItems = [.. (picks ?? []).Select(pick => new WiredNativeItemReference(pick, false))],
        };
        Assert.True(WiredNativeEditorProjection.TryCompile(box.Item.Id, box.Descriptor, native, out var runtime), $"{name} did not compile");
        box.ApplyConfiguration(runtime);
        Assert.True(_room.GetWired().AddBox(box));

        return box;
    }

    private RoomUser PluginActor(int virtualId, int x, int y)
    {
        var actor = virtualId == 1 ? ExecutorActor(x, y) : SecondAvatar(virtualId, x, y);
        actor.Team = Team.None;

        return actor;
    }

    private RoomUser SecondAvatar(int virtualId, int x, int y)
    {
        var client = new TestClient();
        client.SetHabbo(new Habbo { Id = 100 + virtualId, Username = $"guest{virtualId}", CurrentRoom = _room, Access = UserAccess.Empty });
        var user = new RoomUser(100 + virtualId, RoomId, virtualId, _room, client, TestChatEmotions.Unused, new TestRewardProgress()) { X = x, Y = y };
        user.InternalRoomId = virtualId;
        var users = (ConcurrentDictionary<int, RoomUser>)typeof(RoomUserManager).GetField("_users", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(_room.GetRoomUserManager())!;
        users.TryAdd(virtualId, user);
        _room.GetGameMap().Navigation!.Admit(user);
        ExecutorTick();

        return user;
    }

    /// <summary>Runs the Wired passes and then a room tick, which lands the avatars that Wired moved.</summary>
    private void RunWired()
    {
        _room.GetWired().OnFastCycle();
        _room.GetWired().OnCycle();
        _room.GetWired().OnFastCycle();
        ExecutorTick();
    }

    /// <summary>A furni with a state, as a lamp has.</summary>
    private Item Lamp(uint id, int x, int y)
    {
        var lamp = ExecutorFloor(id, x, y);
        lamp.Definition.Modes = 2;
        lamp.ExtraData = new Plus.HabboHotel.Items.DataFormat.LegacyDataFormat { Data = "0" };

        return lamp;
    }

    private static (PluginHookOutcome, WiredHookAnswer) Passes(params byte[] passes) => (PluginHookOutcome.Answered, new(passes, []));

    private static (PluginHookOutcome, WiredHookAnswer) Moves(int avatar, int x, int y) => Actions(new WiredAction(WiredActionKind.MoveAvatar, avatar, 0, x, y, 0, ""));

    private static (PluginHookOutcome, WiredHookAnswer) Actions(params WiredAction[] actions) => (PluginHookOutcome.Answered, new([], actions));

    /// <summary>Stands for the plugin layer. It records each question and answers as the test says.</summary>
    private sealed class RecordingGate : IPluginHookGate
    {
        public Func<WiredPluginDefinition, WiredHookRequest, (PluginHookOutcome Outcome, WiredHookAnswer Answer)> Answer { get; set; } = (_, _) => (PluginHookOutcome.NotRunning, default);

        public ConcurrentQueue<(string Box, WiredHookRequest Request)> Asked { get; } = new();

        public PluginHookOutcome Ask(Room room, WiredPluginDefinition box, in WiredHookRequest request, out WiredHookAnswer answer)
        {
            Asked.Enqueue((box.Name, request));
            (var outcome, answer) = Answer(box, request);

            return outcome;
        }
    }

    /// <summary>Plugin boxes in the Wired registry for one test. They are removed again at the end.</summary>
    private sealed class PluginBoxes : IDisposable
    {
        private static int _next;
        private readonly List<string> _names = [];

        public const string PluginId = "tplug";

        public string Name() => $"{PluginId}_box{Interlocked.Increment(ref _next)}";

        public string Add(WiredBoxCategory category, Func<WiredPluginDefinition, WiredPluginDefinition>? shape = null, string? name = null)
        {
            name ??= Name();
            var code = WiredPluginDefinition.FirstCode + Interlocked.Increment(ref _next);
            var definition = new WiredPluginDefinition(name, PluginId, category, code)
            {
                Needs = WiredNeeds.Actor,
                Fields = category switch
                {
                    WiredBoxCategory.Action => [new(WiredFieldKind.Number, "X", 0, 0, 63, 0), new(WiredFieldKind.Number, "Y", 1, 0, 63, 0)],
                    WiredBoxCategory.Condition => [new(WiredFieldKind.Choice, "Mode", 0, 0, 3, 1) { Options = ["fail", "pass", "throw", "sleep"] }],
                    _ => [new(WiredFieldKind.Number, "Key", 0, 0, 100, 0)],
                },
            };
            WiredBoxRegistry.AddPlugin((shape?.Invoke(definition) ?? definition).Descriptor());
            _names.Add(name);

            return name;
        }

        public void Dispose()
        {
            foreach (var name in _names) {
                WiredBoxRegistry.RemovePlugin(name);
            }
        }
    }
}
