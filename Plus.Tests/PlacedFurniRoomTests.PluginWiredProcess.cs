using Plus.HabboHotel.Items.Plugins;
using Plus.HabboHotel.Items.Wired.Configuration;
using Plus.HabboHotel.Rooms;
using Plus.Plugins;
using Plus.Tests.Plugins;
using Xunit;

namespace Plus.Tests;

// Wired boxes of the Wirer test plugin, run by a real plugin process in a room.
public partial class PlacedFurniRoomTests
{
    [Fact]
    public async Task ARealPluginEffectMovesTheActor()
    {
        await using var harness = await WirerHarness();
        var actor = PluginActor(1, 0, 1);
        PlaceBox(200, "wirer_ping", [0]);
        PlaceBox(201, "wirer_move", [2, 1]);

        Assert.True(_room.GetWired().FirePluginTrigger("wirer_ping", actor, null, 0));
        RunWired();

        Assert.Equal((2, 1), (actor.X, actor.Y));
        Assert.True(harness.Status("wirer").HooksAnswered > 0);
    }

    [Theory]
    [InlineData(1, 2, 1)]
    [InlineData(0, 0, 3)]
    [InlineData(2, 0, 1)]
    [InlineData(3, 0, 1)]
    public async Task ARealConditionPassesFailsOrIsSkipped(int mode, int x, int y)
    {
        await using var harness = await WirerHarness();
        var actor = PluginActor(1, 0, 1);
        PlaceBox(200, "wirer_ping", [0]);
        PlaceBox(201, "wirer_check", [mode]);
        PlaceBox(202, "wirer_move", [2, 1]);
        PlaceBox(203, "wirer_move_else", [0, 3]);

        _room.GetWired().FirePluginTrigger("wirer_ping", actor, null, 0);
        RunWired();

        Assert.Equal((x, y), (actor.X, actor.Y));
    }

    [Fact]
    public async Task ATriggerThatThePluginFiresRunsItsStack()
    {
        await using var harness = await WirerHarness();
        var actor = PluginActor(1, 0, 1);
        PlaceBox(200, "wirer_ping", [0]);
        PlaceBox(201, "wirer_fire", [7]);
        PlaceBox(210, "wirer_ping", [7], x: 2, y: 3);
        PlaceBox(211, "wirer_move", [2, 1], x: 2, y: 3);

        _room.GetWired().FirePluginTrigger("wirer_ping", actor, null, 0);
        RunWired();
        RunWired();

        Assert.Equal((2, 1), (actor.X, actor.Y));
    }

    [Fact]
    public async Task TheHookBringsWhatTheBoxAskedFor()
    {
        await using var harness = await WirerHarness();
        var actor = PluginActor(1, 0, 1);
        actor.Team = HabboHotel.Rooms.Games.Teams.Team.Green;
        // A plugin writes a text state only into a furni of its own interaction.
        var lamp = Lamp(300, 1, 2);
        lamp.Definition.InteractionName = "wirer_lamp";
        PluginFurni.Add(new PluginInteraction("wirer_lamp", "wirer", Plus.Plugin.Protocol.FurniHookStep.None));

        try {
            PlaceBox(200, "wirer_ping", [0]);
            PlaceBox(201, "wirer_tell", [(int)HabboHotel.Rooms.Games.Teams.Team.Green], picks: [lamp.Id], text: "note");

            _room.GetWired().FirePluginTrigger("wirer_ping", actor, null, 0);
            RunWired();

            Assert.Equal("owner|note|1|1|1", lamp.LegacyDataString);
        }
        finally {
            PluginFurni.Remove("wirer_lamp");
        }
    }

    [Fact]
    public async Task ABoxOfAPluginThatIsOffDoesNothingAndKeepsItsSettings()
    {
        await using var harness = await WirerHarness();
        var actor = PluginActor(1, 0, 1);
        PlaceBox(200, "wirer_ping", [0]);
        var move = PlaceBox(201, "wirer_move", [2, 1]);
        await harness.Manager.DisableAsync("wirer");

        _room.GetWired().FirePluginTrigger("wirer_ping", actor, null, 0);
        RunWired();

        Assert.Equal((0, 1), (actor.X, actor.Y));
        Assert.Equal([2, 1], move.Configuration.IntParams.ToArray());

        await harness.Manager.EnableAsync("wirer");
        await harness.WaitFor("wirer", PluginState.Active);
        _room.GetWired().FirePluginTrigger("wirer_ping", actor, null, 0);
        RunWired();

        Assert.Equal((2, 1), (actor.X, actor.Y));
    }

    private async Task<PluginHarness> WirerHarness()
    {
        var harness = new PluginHarness(options =>
        {
            // A busy machine must not make a normal answer late. The sleeping condition still answers after this limit.
            options.HookMicroseconds = 1_000_000;
            options.RoomHookBudgetMicroseconds = 10_000_000;
            options.PlayerHookBudgetMicroseconds = 10_000_000;
            options.ProcessHookBudgetMicroseconds = 10_000_000;
        }).Add("wirer");
        await harness.Started();
        await harness.WaitFor("wirer", PluginState.Active);
        Assert.True(WiredBoxRegistry.TryGetPlugin("wirer_move", out _));
        _room.GetWired().PluginGate = new PluginHookGate(harness.Manager);

        return harness;
    }
}
