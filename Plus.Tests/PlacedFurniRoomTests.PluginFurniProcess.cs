using System.Diagnostics;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.Plugins;
using Plus.Plugins;
using Plus.Tests.Plugins;
using Xunit;

namespace Plus.Tests;

// Furni interactions of the Furnisher test plugin, answered by a real plugin process in a room.
public partial class PlacedFurniRoomTests
{
    [Fact]
    public async Task ARealPluginInteractionAnswersAUseAWalkAndAMove()
    {
        await using var harness = await FurnisherHarness();
        var lamp = PluginLamp(300, 1, 1, "furnisher_lamp");
        var actor = PluginActor(1, 1, 0);

        lamp.Interactor.OnTrigger(_client, lamp, 3, true);
        Assert.Equal("use owner 3 True", lamp.LegacyDataString);

        _room.GetWired().DispatchWalkTransition(actor, [], [lamp]);
        Assert.Equal(11, actor.CarryItemId);

        PlacementService(() => { }).Move(_room, _client, lamp.Id, 2, 3, 0);
        Assert.Equal("moved from 1,1,0 to 2,3,0 by 7", lamp.LegacyDataString);
        Assert.True(harness.Status("furnisher").HooksAnswered >= 3);
    }

    [Fact]
    public async Task AFurniOfAPluginThatIsOffIsAPlainFurniAndKeepsItsState()
    {
        await using var harness = await FurnisherHarness();
        var lamp = PluginLamp(300, 1, 1, "furnisher_lamp");
        PluginActor(1, 1, 0);
        lamp.Interactor.OnTrigger(_client, lamp, 3, true);
        await harness.Manager.DisableAsync("furnisher");
        lamp.LegacyDataString = "0";

        lamp.Interactor.OnTrigger(_client, lamp, 0, true);

        Assert.Equal("1", lamp.LegacyDataString);
        Assert.True(PluginFurni.TryGetInteraction("furnisher_lamp", out _));
    }

    [Fact]
    public async Task ASlowPluginNeverStopsTheRoom()
    {
        await using var harness = await FurnisherHarness(hookMicroseconds: 20_000);
        var slow = PluginLamp(300, 1, 1, "furnisher_slow");
        PluginActor(1, 1, 0);

        // The first question to a hook gets a longer time limit, so the second one shows the normal limit.
        slow.Interactor.OnTrigger(_client, slow, 0, true);
        var clock = Stopwatch.StartNew();
        slow.Interactor.OnTrigger(_client, slow, 0, true);

        Assert.True(clock.ElapsedMilliseconds < 1000, $"The use waited {clock.ElapsedMilliseconds} ms.");
        Assert.Equal("0", slow.LegacyDataString);
    }

    private async Task<PluginHarness> FurnisherHarness(int hookMicroseconds = 1_000_000)
    {
        var harness = new PluginHarness(options =>
        {
            // A busy machine must not make a normal answer late. The slow interaction still answers after this limit.
            options.HookMicroseconds = hookMicroseconds;
            options.RoomHookBudgetMicroseconds = 10_000_000;
            options.PlayerHookBudgetMicroseconds = 10_000_000;
            options.ProcessHookBudgetMicroseconds = 10_000_000;
        }).Add("furnisher");
        await harness.Started();
        await harness.WaitFor("furnisher", PluginState.Active);
        _room.GetWired().PluginGate = new PluginHookGate(harness.Manager);

        return harness;
    }
}
