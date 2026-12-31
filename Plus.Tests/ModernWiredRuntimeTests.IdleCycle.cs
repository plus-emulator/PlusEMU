using System.Reflection;
using Plus.HabboHotel.Items.Wired;
using Plus.HabboHotel.Items.Wired.Modern.Triggers;
using Plus.HabboHotel.Rooms.Instance;
using Xunit;

namespace Plus.Tests;

public partial class ModernWiredRuntimeTests
{
    [Fact]
    public void IdleCyclesReindexMovedBoxesAndDiscardDetachedReplacements()
    {
        var (room, _, items) = World();
        var wired = new WiredComponent(room, TestLogging.Logger, TimeProvider.System, TestRoomSettings.Empty, TestWiredRoomSettingsFactory.Instance,
            TestWiredConfigurationStore.Instance, TestWiredDatabase.Instance, TestWiredRewardService.Instance, TestBotManagementStore.Instance,
            TestWiredClients.Empty, TestGroupManager.Empty, TestWiredDefinitions.Unused, TestWiredCommands.Unused, TestWiredAccess.Unused, TestItemRuntime.Travel);
        const string name = "wf_trg_says_something";
        var item = items[1] = MakeItem(1, name);
        var box = new WiredModernTrigger(room, item, Descriptor(name));
        Assert.True(wired.AddBox(box));

        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        var engine = (WiredStackEngine)typeof(WiredComponent).GetField("_engine", flags)!.GetValue(wired)!;
        var stacks = (Dictionary<(int, int), IWiredItem[]>)typeof(WiredStackEngine).GetField("_stacks", flags)!.GetValue(engine)!;
        engine.OnCycle();
        engine.OnCycle();
        Assert.Same(box, Assert.Single(stacks[(0, 0)]));

        item.SetState(1, 2, 0);
        engine.OnCycle();
        Assert.False(stacks.ContainsKey((0, 0)));
        Assert.Same(box, Assert.Single(stacks[(1, 2)]));

        box.Item = items[1] = MakeItem(1, name);
        engine.OnCycle();
        Assert.Empty(stacks);
        Assert.False(wired.TryGet(1, out _));
    }
}
