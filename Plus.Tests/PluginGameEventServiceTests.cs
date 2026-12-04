using System.Reflection;
using Microsoft.Extensions.Logging.Abstractions;
using Plus.Database;
using Plus.HabboHotel.Achievements;
using Plus.HabboHotel.Badges;
using Plus.HabboHotel.Friends;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.PathFinding;
using Plus.HabboHotel.Talents;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Rooms.Instance;
using Plus.Plugins;
using Plus.Tests.Plugins;
using Xunit;

namespace Plus.Tests;

/// <summary>The places in the game outside a room pass that tell plugins about achievements, trades and loaded rooms.</summary>
public sealed class PluginGameEventServiceTests
{
    private readonly RecordingPluginEvents _events = new();
    private readonly GamePlugins _plugins = new();

    public PluginGameEventServiceTests() => _plugins.Attach(_events);

    private static T Proxy<T>(Func<string, object?[], object?> call) where T : class => CatalogSnapshotTestSupport.Proxy<T>(call);

    [Fact]
    public void EachUnlockedAchievementLevelIsToldToThePluginsAfterTheWalletIsReleased()
    {
        var habbo = new Habbo
        {
            Id = 7,
            Username = "user",
            Access = UserAccess.Empty,
            HabboStats = new(0, 0, 0, 0, 0, 0, 0, 0, 0, "old"),
            Inventory = new Plus.HabboHotel.Users.Inventory.InventoryComponent(),
        };
        var (client, _) = HabbiconTestSupport.Client(habbo);
        habbo.Client = client;
        var database = Proxy<IDatabase>((method, _) => method == "Connection" ? new PlacedFurniRoomTests.NoOpConnection() : throw new InvalidOperationException(method));
        var badges = Proxy<IBadgeManager>((method, _) => method == nameof(IBadgeManager.ReplaceBadge) ? Task.FromResult(false) : throw new InvalidOperationException(method));
        var talents = Proxy<ITalentTrackProgressionService>((method, _) => method == "Progress" ? null : throw new InvalidOperationException(method));
        var messenger = Proxy<IMessengerDataLoader>((method, _) => method == "BroadcastStatusUpdate" ? null : throw new InvalidOperationException(method));
        var manager = new AchievementManager(null!, database, badges, talents, messenger, _plugins);
        var achievement = new Achievement { Id = 1, GroupName = "ACH_Test", Category = "identity" };
        achievement.AddLevel(new AchievementLevel(1, 0, 5, 1));
        achievement.AddLevel(new AchievementLevel(2, 0, 5, 3));
        manager.Achievements.Add("ACH_Test", achievement);
        _plugins.PlayerLoggedIn(habbo);
        _events.Forget();
        var heldTheWallet = false;
        _events.Told = _ => heldTheWallet |= Monitor.IsEntered(habbo.WalletSync);

        Assert.True(manager.ProgressAchievement(client, "ACH_Test", 5));

        Assert.Equal(["achievement 7 ACH_Test level 1", "achievement 7 ACH_Test level 2"], _events.Seen);
        Assert.False(heldTheWallet);
    }

    [Fact]
    public void ACompletedTradeIsToldToThePluginsAfterTheInventoriesAreReleased()
    {
        using var f = new TradeConfirmationServiceTests.TradeFixture();
        f.Room.Id = 42;
        typeof(Room).GetField("_plugins", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(f.Room, _plugins);
        var (alice, bob) = (f.Join(1, 7), f.Join(2, 8));
        _plugins.PlayerLoggedIn(alice.Habbo);
        _plugins.PlayerLoggedIn(bob.Habbo);
        _events.Forget();
        var heldAnInventory = false;
        _events.Told = _ => heldAnInventory |= Monitor.IsEntered(alice.Habbo.InventoryMutationSync) || Monitor.IsEntered(bob.Habbo.InventoryMutationSync);
        f.Start(alice, bob);

        f.Trades.Accept(alice.Session);
        f.Trades.Accept(bob.Session);
        f.Trades.Confirm(alice.Session);

        Assert.Empty(_events.Seen);

        f.Trades.Confirm(bob.Session);

        Assert.Equal(["trade 1 2 room 42"], _events.Seen);
        Assert.False(heldAnInventory);
    }

    [Fact]
    public void ATradeThatFailsIsNotToldToThePlugins()
    {
        using var f = new TradeConfirmationServiceTests.TradeFixture();
        typeof(Room).GetField("_plugins", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(f.Room, _plugins);
        var (alice, bob) = (f.Join(1, 7), f.Join(2, 8));
        _plugins.PlayerLoggedIn(alice.Habbo);
        _plugins.PlayerLoggedIn(bob.Habbo);
        _events.Forget();
        f.Start(alice, bob);
        f.Store.LogFailure = new InvalidOperationException("Injected log failure");

        f.Trades.Accept(alice.Session);
        f.Trades.Accept(bob.Session);
        f.Trades.Confirm(alice.Session);
        f.Trades.Confirm(bob.Session);

        Assert.Empty(_events.Seen);
    }

    [Fact]
    public void ALoadedRoomIsToldOnceAfterTheLoadingLockIsReleased()
    {
        var data = new RoomData { Id = 42, Name = "Lobby", OwnerId = 7, OwnerName = "owner" };
        var loader = Proxy<IRoomDataLoader>((method, args) =>
        {
            args[1] = (uint)args[0]! == 42 ? data : null;

            return (uint)args[0]! == 42;
        });
        var dataFactory = Proxy<IRoomDataLoaderFactory>((_, _) => loader);
        var roomFactory = Proxy<IRoomFactory>((method, args) =>
        {
            Assert.Equal("Create", method);
            var room = new Room((RoomData)args[0]!, [], NullLogger<RoomNavigation>.Instance, NullLogger.Instance, TestRoomAchievements.Unused, TestRoomOwners.Unused,
                plugins: _plugins);
            typeof(Room).GetField("_wiredComponent", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(room, new WiredComponent(room, TestLogging.Logger,
                TimeProvider.System, TestRoomSettings.Empty, TestWiredRoomSettingsFactory.Instance, TestWiredConfigurationStore.Instance, TestWiredDatabase.Instance,
                TestWiredRewardService.Instance, TestBotManagementStore.Instance, TestWiredClients.Empty, TestGroupManager.Empty, TestWiredDefinitions.Unused,
                TestWiredCommands.Unused, TestWiredAccess.Unused, TestItemRuntime.Travel));

            return room;
        });
        var manager = new RoomManager(NullLogger<RoomManager>.Instance, EditorTestSupport.UntouchableDatabase(), null!, TimeProvider.System, roomFactory, dataFactory);
        var loading = typeof(RoomManager).GetField("_roomLoadingSync", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(manager)!;
        var heldTheLoadingLock = false;
        _events.Told = _ => heldTheLoadingLock |= Monitor.IsEntered(loading);

        Assert.True(manager.TryLoadRoom(42, out var first));
        Assert.True(manager.TryLoadRoom(42, out var again));

        Assert.Same(first, again);
        Assert.Equal(["loaded room 42 Lobby owner 7 owner"], _events.Seen);
        Assert.False(heldTheLoadingLock);
    }
}
