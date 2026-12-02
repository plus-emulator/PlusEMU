using System.Reflection;
using Plus.HabboHotel.Quests;
using Plus.HabboHotel.Rewards;
using Plus.HabboHotel.Rooms;
using Plus.Plugins;
using Plus.Tests.Plugins;
using Xunit;

namespace Plus.Tests;

// The room tells plugins when an avatar falls asleep and when it wakes up.
public sealed partial class WiredGlideConveyorTests
{
    private static RecordingPluginEvents PluginsWatch(Fixture f, RoomUser avatar)
    {
        var events = new RecordingPluginEvents();
        var plugins = new GamePlugins();
        plugins.Attach(events);
        typeof(Room).GetField("_plugins", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(f.Room, plugins);
        var habbo = avatar.GetClient()!.GetHabbo();
        avatar.UserId = habbo.Id;
        plugins.PlayerLoggedIn(habbo);
        plugins.PlayerEnteredRoom(habbo, f.Room, avatar);
        events.Forget();

        return events;
    }

    [Fact]
    public void AnAvatarThatFallsAsleepByTimeIsToldToPlugins()
    {
        var f = new Fixture([(ObservedSubjectId, 9, 9, 0.0, 0, "bc_tile_1", null)], live: true);
        f.Room.Behavior = RoomBehaviorSettings.Default with { IdleSleepTimeoutSeconds = 1 };
        var owner = f.Walker(1, 6, 10, 6, 11);
        var events = PluginsWatch(f, owner);

        f.Advance(3000);

        Assert.True(owner.IsAsleep);
        Assert.Equal(["idle 1"], events.Seen);
    }

    [Fact]
    public void AnAvatarThatSleepsByActionAndWakesUpIsToldToPlugins()
    {
        var f = new Fixture([(ObservedSubjectId, 9, 9, 0.0, 0, "bc_tile_1", null)], live: true);
        var owner = f.Walker(1, 6, 10, 6, 11);
        f.Advance(1000);
        var events = PluginsWatch(f, owner);
        var service = new RoomAvatarActionService(TimeProvider.System, NoOp<IQuestManager>.Create(), NoOp<IRewardTrackManager>.Create());

        f.Owned(() => service.PerformAction(f.Room, owner.GetClient()!, 5));
        Assert.Equal(["idle 1"], events.Seen);

        f.Owned(() => service.PerformAction(f.Room, owner.GetClient()!, 1));
        f.Advance(500);

        Assert.False(owner.IsAsleep);
        Assert.Equal(["idle 1", "awake 1"], events.Seen);
    }
}
