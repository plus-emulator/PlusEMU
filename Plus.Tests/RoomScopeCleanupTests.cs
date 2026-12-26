using System.Collections.Concurrent;
using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.AI;
using Plus.HabboHotel.Rooms.AI.Speech;
using Plus.HabboHotel.Rooms.PathFinding;
using Plus.HabboHotel.Users.Inventory.Furniture;
using Plus.HabboHotel.Rooms.Instance;
using Xunit;

namespace Plus.Tests;

[Collection("Placed furni room")]
public sealed class RoomScopeCleanupTests
{
    [Fact]
    public async Task HealthChecksCountOnlyTheCurrentPass()
    {
        var clock = new CycleClock();
        using var fixture = new Fixture(initialize: room => Set(room, "_interactionClock", clock), clock: new CycleClock());
        fixture.Manager.OnCycle();
        var room = fixture.Create(17);

        for (var pass = 0; pass < 2; pass++) {
            using var started = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            Assert.True(RoomCycle.TryStart(room, () => { started.Set(); release.Wait(); }));

            try {
                Assert.True(started.Wait(TimeSpan.FromSeconds(10)));
                clock.Now += TimeSpan.FromMinutes(2);

                for (var check = 0; check < 45; check++) {
                    Assert.Null(await CheckHealth(fixture.Manager));
                }

                if (pass == 1) {
                    Assert.Equal(room.Id, await CheckHealth(fixture.Manager));
                }
            }
            finally {
                release.Set();
                await room.ProcessTask.WaitAsync(TimeSpan.FromSeconds(10));
            }
        }

        Assert.Null(await CheckHealth(fixture.Manager));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task HealthIgnoresIdleCloseButDetectsAPassBlockingUnload(bool idle)
    {
        var clock = new CycleClock();
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        using var fixture = new Fixture(() => { entered.Set(); release.Wait(); }, InitializeUsers, clock);
        var room = fixture.Create(1);
        Set(room, "_interactionClock", clock);
        Set(room, "_rooms", fixture.Manager);
        room.IdleTime = 65;
        Assert.True(RoomCycle.TryStart(room, idle ? room.ProcessRoom : () => room.RunFastPass(() => { entered.Set(); release.Wait(); })));
        var unload = Task.CompletedTask;

        try {
            Assert.True(entered.Wait(TimeSpan.FromSeconds(10)));

            if (!idle) {
                unload = OwnThread(() => fixture.Manager.UnloadRoom(room.Id));
                Assert.True(SpinWait.SpinUntil(() => fixture.Manager.Count == 0, TimeSpan.FromSeconds(10)));
            }

            Assert.Equal(0, fixture.Manager.Count);
            clock.Now += TimeSpan.FromMinutes(2);

            for (var check = 0; check < 45; check++) {
                Assert.Null(await CheckHealth(fixture.Manager));
            }

            Assert.Equal(idle ? null : (uint?)room.Id, await CheckHealth(fixture.Manager));
        }
        finally {
            release.Set();
            await Task.WhenAll(room.ProcessTask, unload).WaitAsync(TimeSpan.FromSeconds(10));
        }
    }

    private static async Task<uint?> CheckHealth(IRoomManager rooms)
    {
        var reply = new TaskCompletionSource<(uint? Room, bool OnPool)>(TaskCreationOptions.RunContinuationsAsynchronously);
        rooms.CheckHealth(id => reply.SetResult((id, Thread.CurrentThread.IsThreadPoolThread)));
        Assert.False(reply.Task.IsCompleted);
        await OwnThread(rooms.OnCycle);
        var result = await reply.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(result.OnPool);

        return result.Room;
    }

    [Fact]
    public void OnlyTheStuckRoomIsClosedUntilItsDeadline()
    {
        var clock = new CycleClock();
        using var fixture = new Fixture(clock: clock);
        IRoomManager rooms = fixture.Manager;
        var blocked = fixture.Create(1);
        var other = fixture.Create(2);
        rooms.BlockRoom(blocked.Id, clock.Now.AddMinutes(10));
        clock.Now += TimeSpan.FromSeconds(599);
        Assert.False(rooms.TryLoadRoom(blocked.Id, out _));
        Assert.True(rooms.TryLoadRoom(other.Id, out _));
        clock.Now += TimeSpan.FromSeconds(1);
        Assert.True(rooms.TryLoadRoom(blocked.Id, out _));
    }

    [Fact]
    public async Task ShutdownWaitsForRoomSavesBeforeTheDeadline()
    {
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        using var fixture = new Fixture(() => { entered.Set(); release.Wait(); });
        fixture.Create(1);
        var closing = OwnThread(() => fixture.Manager.Dispose(TimeSpan.FromSeconds(10)));

        try {
            Assert.True(entered.Wait(TimeSpan.FromSeconds(10)));
            await Task.Delay(100);
            Assert.False(closing.IsCompleted);
        }
        finally {
            release.Set();
            await closing.WaitAsync(TimeSpan.FromSeconds(10));
        }
    }

    [Fact]
    public async Task ShutdownSavesOtherRoomsWhenOneFailsAndOneHoldsItsLock()
    {
        using var fixture = new Fixture();
        var stuck = fixture.Create(1);
        var broken = fixture.Create(2);
        var healthy = fixture.Create(3);
        broken.MutedUsers = null!;
        using var held = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var pass = OwnThread(() =>
        {
            lock (stuck.NavigationSync) {
                held.Set();
                release.Wait();
            }
        });

        try {
            Assert.True(held.Wait(TimeSpan.FromSeconds(10)));
            await OwnThread(() => fixture.Manager.Dispose(TimeSpan.FromSeconds(1))).WaitAsync(TimeSpan.FromSeconds(4));
            Assert.True(healthy.MDisposed);
            Assert.False(fixture.Manager.TryGetRoom(broken.Id, out _));
        }
        finally {
            release.Set();
            await pass;
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FailedTeardownReleasesScopeAndAllowsSameRoomToBeCreated(bool failBeforeDispose)
    {
        using var fixture = new Fixture();
        var room = fixture.Create(1);

        if (failBeforeDispose) {
            Set(room, "_wiredComponent", null);
        }
        else {
            room.MutedUsers = null!;
        }

        Assert.Throws<NullReferenceException>(() => fixture.Manager.UnloadRoom(1));
        Assert.Equal(1, fixture.Disposed);
        fixture.Manager.UnloadRoom(1);
        Assert.Equal(1, fixture.Disposed);
        Assert.NotSame(room, fixture.Create(1));
    }

    [Fact]
    public async Task LoadingDuringScopeDisposalRefusesWithoutHoldingOtherRoomOperations()
    {
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        using var fixture = new Fixture(() => { entered.Set(); Assert.True(release.Wait(TimeSpan.FromSeconds(10))); });
        fixture.Create(1);
        var unloading = OwnThread(() => fixture.Manager.UnloadRoom(1));

        try {
            Assert.True(entered.Wait(TimeSpan.FromSeconds(10)));
            Assert.False(fixture.Manager.TryLoadRoom(1, out var during));
            Assert.Null(during);
            fixture.Manager.UnloadRoom(1);
            Assert.Equal(1, fixture.Disposed);
            // A different room can complete its admission while this scope is disposing.
            Assert.Equal(2u, fixture.Create(2).Id);
        }
        finally {
            release.Set();
            await unloading.WaitAsync(TimeSpan.FromSeconds(10));
        }

        Assert.Equal(1, fixture.Disposed);
        Assert.Equal(1u, fixture.Create(1).Id);
    }

    [Fact]
    public void ScopeDisposalFailureClearsTheUnloadingMarker()
    {
        using var fixture = new Fixture(() => throw new InvalidOperationException("scope"));
        fixture.Create(1);
        Assert.Throws<InvalidOperationException>(() => fixture.Manager.UnloadRoom(1));
        // No stale scope remains, even when disposing its service failed.
        Assert.Equal(1u, fixture.Create(1).Id);
        var marker = (System.Collections.IEnumerable)typeof(RoomManager).GetField("_unloadingRooms", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(fixture.Manager)!;
        Assert.Empty(marker);
    }

    [Theory]
    [InlineData(false, null)]
    [InlineData(true, null)]
    [InlineData(false, nameof(IRoomUserStore.SavePet))]
    [InlineData(true, nameof(IRoomUserStore.SavePet))]
    [InlineData(false, nameof(IRoomUserStore.UpdateUserCount))]
    [InlineData(true, nameof(IRoomUserStore.UpdateUserCount))]
    public void UserPersistenceFailureStillFlushesWallItemsAndReleasesScope(bool v2, string? failingWrite)
    {
        var calls = new List<string>();
        var users = new TeardownUserStore(failingWrite, calls);
        var items = new TeardownItemStore(calls);
        using var fixture = new Fixture(() => calls.Add("scope"), room =>
        {
            var map = new Gamemap(room, new RoomModel("test", 0, 0, 0, 0, "000\r000\r000", 0, 0, false), TestLogging.Navigation, TestRoomSettings.Empty, TestGroupManager.Empty, TestNavigationDatabase.Instance, TestNavigationRewards.Instance);
            Set(room, "_interactionClock", TimeProvider.System);
            Set(room, "_gamemap", map);
            Set(room, "_roomItemHandling", new RoomItemHandling(room, items, TestRoomItemMetadataStore.Instance, TestGameClientManager.Empty, TestLanguageManager.RoomItems, TestItemRuntime.Interactors, TestItemRuntime.Travel, TestRewardProgress.Unused));
            Set(room, "_roomUserManager", new RoomUserManager(room, users, TimeProvider.System, TestRewardProgress.Unused, TestChatEmotions.Unused, TestBotAiFactory.Inert, TestGameClientManager.Empty, TestItemRuntime.Travel, TestItemRuntime.Settings));
            TestRoomUserSnapshots.Install(room);

            if (v2) {
                typeof(Gamemap).GetField("<Navigation>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .SetValue(map, new RoomNavigation(room, map.StaticModel, new() { }, TestLogging.Navigation, TestGroupManager.Empty, TestNavigationDatabase.Instance, TestNavigationRewards.Instance));
            }

            map.GenerateMaps();
        });
        var room = fixture.Create(1);
        var handler = room.GetRoomItemHandler();
        var wall = new Item
        {
            Id = 50,
            RoomId = room.Id,
            UserId = 7,
            OwnerId = 7,
            Definition = new ItemDefinition { Type = ItemType.Wall, ItemName = "poster" },
            WallCoordinates = ":w=1,1 l=1,1 l"
        };
        wall.ExtraData = FurniExtraData.Load(wall.Definition, "initial", true);
        handler.LoadFurniture([wall]);
        wall.WallCoordinates = ":w=2,2 l=3,4 r";
        wall.LegacyDataString = "changed";
        handler.UpdateItem(wall);
        var speeches = new List<RandomSpeech>();
        var bot = new RoomBot(20, room.Id, "pet", "freeroam", "pet", "", "", 1, 1, 0, 0,
            0, 0, 0, 0, ref speeches, "M", 0, 7, false, 0, false, 0);
        var pet = new Pet(20, 7, room.Id, "pet", 0, "0", "FFFFFF", 1, 80, 90, 0,
            DateTimeOffset.UnixEpoch, 1, 1, 0, 0, 0, 1, -1, "-1", "owner")
        {
            DbState = PetDatabaseUpdateState.NeedsUpdate
        };
        var roomUsers = room.GetRoomUserManager();
        roomUsers.DeployBot(bot, pet);
        Assert.Same(wall, handler.GetItem(wall.Id));
        Assert.Empty(calls);

        var failure = Record.Exception(() => fixture.Manager.UnloadRoom(room.Id));

        Assert.True(items.Saved.Count == 1, $"Pending wall item was not flushed. Unload failure: {failure}");
        Assert.Equal(new RoomItemSave(50, 1, 7, 0, 0, 0, 0, 0, "changed", ":w=2,2 l=3,4 r", true), items.Saved[0]);
        Assert.Null(failure);
        Assert.Equal(new[] { nameof(IRoomUserStore.SavePet), nameof(IRoomUserStore.UpdateUserCount), "SaveMoved", "scope" }, calls);
        Assert.Empty(handler.GetWallAndFloor);
        Assert.Equal((0, 0, 0), (roomUsers.UserCount, roomUsers.PetCount, room.UsersNow));
        Assert.False(fixture.Manager.TryGetRoom(room.Id, out _));
        Assert.Null(room.GetRoomUserManager());
        Assert.Null(room.GetRoomItemHandler());
        Assert.Equal(1, fixture.Disposed);
        fixture.Manager.UnloadRoom(room.Id);
        Assert.Equal(1, fixture.Disposed);
        Assert.Single(items.Saved);
        var marker = (System.Collections.IEnumerable)typeof(RoomManager).GetField("_unloadingRooms", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(fixture.Manager)!;
        Assert.Empty(marker);
        Assert.NotSame(room, fixture.Create(room.Id));
    }

    [Fact]
    public async Task ABusyRoomDoesNotBlockOtherRoomsOrCrashFromMissedTicks()
    {
        var clock = new CycleClock();
        using var fixture = new Fixture(initialize: InitializeUsers, clock: clock);
        var stuck = fixture.Create(1);
        var other = fixture.Create(2);
        using var started = new ManualResetEventSlim();
        using var gate = new ManualResetEventSlim();
        Assert.True(RoomCycle.TryStart(stuck, () =>
        {
            lock (stuck.NavigationSync) {
                started.Set();
                gate.Wait();
            }
        }));
        Assert.True(started.Wait(TimeSpan.FromSeconds(30)));

        try {
            for (var tick = 0; tick <= 30; tick++) {
                clock.Now += RoomCycle.Interval;
                await OwnThread(fixture.Manager.OnCycle).WaitAsync(TimeSpan.FromSeconds(30));
                await other.ProcessTask.WaitAsync(TimeSpan.FromSeconds(30));
            }

            Assert.False(stuck.IsCrashed);
            Assert.True(fixture.Manager.TryGetRoom(stuck.Id, out _));
            var otherPass = other.ProcessTask;
            clock.Now += RoomCycle.Interval;
            await OwnThread(fixture.Manager.OnCycle).WaitAsync(TimeSpan.FromSeconds(30));
            Assert.NotSame(otherPass, other.ProcessTask);
            await other.ProcessTask.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.False(other.IsCrashed);
            Assert.True(fixture.Manager.TryGetRoom(other.Id, out _));
        }
        finally {
            gate.Set();
        }

        await stuck.ProcessTask.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(fixture.Manager.TryGetRoom(stuck.Id, out _));
    }

    private static void InitializeUsers(Room room) => Set(room, "_roomUserManager", new RoomUserManager(room, new TeardownUserStore(null, []),
        TimeProvider.System, TestRewardProgress.Unused, TestChatEmotions.Unused, TestBotAiFactory.Inert, TestGameClientManager.Empty, TestItemRuntime.Travel,
        TestItemRuntime.Settings));

    // A room pass or unload can sit on a busy thread pool for seconds, so each test side gets its own thread.
    private static Task OwnThread(Action work) =>
        Task.Factory.StartNew(work, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    private sealed class CycleClock : TimeProvider
    {
        public DateTimeOffset Now = DateTimeOffset.UnixEpoch.AddSeconds(1);
        public override DateTimeOffset GetUtcNow() => Now;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => (Now - DateTimeOffset.UnixEpoch).Ticks;
    }

    private sealed class TeardownUserStore(string? failingWrite, List<string> calls) : IRoomUserStore
    {
        public void SavePet(RoomPetSave pet) => Write(nameof(SavePet));
        public void UpdateUserCount(uint roomId, int count) => Write(nameof(UpdateUserCount));
        private void Write(string method)
        {
            calls.Add(method);

            if (method == failingWrite) {
                throw new InvalidOperationException("teardown " + method);
            }
        }
        public void SaveBot(RoomBotSave bot) => throw new NotSupportedException();
        public void RecordExit(uint roomId, int userId, DateTimeOffset exitedAt, int usersNow) => throw new NotSupportedException();
    }

    private sealed class TeardownItemStore(List<string> calls) : IRoomItemStore
    {
        public List<RoomItemSave> Saved { get; } = [];
        public void SaveMoved(IReadOnlyList<RoomItemSave> items)
        {
            calls.Add("SaveMoved");
            Saved.AddRange(items);
        }
        public void AssignOwner(uint itemId, int userId) => throw new NotSupportedException();
        public void ClearRoom(uint itemId) => throw new NotSupportedException();
        public void SaveWallPosition(uint itemId, string wallPosition) => throw new NotSupportedException();
        public void PlaceFloor(uint itemId, uint roomId, int x, int y, double z, int rotation) => throw new NotSupportedException();
        public void PlaceWall(uint itemId, uint roomId, int x, int y, double z, int rotation, string wallPosition) => throw new NotSupportedException();
    }

    private sealed class Fixture : IDisposable
    {
        private readonly ServiceProvider _provider;
        private readonly ScopedRoomFactory _factory;
        public int Disposed;
        public RoomManager Manager { get; }
        public Fixture(Action? dispose = null, Action<Room>? initialize = null, TimeProvider? clock = null)
        {
            var services = new ServiceCollection();
            services.AddSingleton<Plus.HabboHotel.Achievements.IAchievementManager>(TestRoomAchievements.Unused);
            services.AddSingleton<IRoomManager>(TestRoomOwners.Unused);
            services.AddScoped<Probe>(_ => new Probe(() => { Disposed++; dispose?.Invoke(); }));
            services.AddScoped<IRoomComponent>(provider => new MinimalComponent(provider.GetRequiredService<Probe>(), initialize));
            _provider = services.BuildServiceProvider();
            _factory = new ScopedRoomFactory(_provider.GetRequiredService<IServiceScopeFactory>(), TestLogging.Navigation, TestLogging.Factory);
            Manager = new RoomManager(NullLogger<RoomManager>.Instance, null!, null!, clock ?? TimeProvider.System, _factory, new TestRoomDataLoaderFactory());
        }
        public Room Create(uint id)
        {
            var room = _factory.Create(new RoomData { Id = id });
            var rooms = (ConcurrentDictionary<uint, Room>)typeof(RoomManager).GetField("_rooms", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(Manager)!;
            Assert.True(rooms.TryAdd(id, room));

            return room;
        }
        public void Dispose()
        {
            // Scope failures are deliberately exercised; each lease was already removed.
            try {
                _factory.Dispose();
            }
            catch (InvalidOperationException) { }

            _provider.Dispose();
        }
    }
    private sealed class Probe(Action dispose) : IDisposable
    {
        public void Dispose() => dispose();
    }
    private sealed class MinimalComponent(Probe probe, Action<Room>? initialize) : IRoomComponent
    {
        public void Initiate(Room room)
        {
            _ = probe;
            room.MutedUsers = [];
            room.UsersWithRights = [];
            room.WordFilterList = [];
            Set(room, "_tents", new Dictionary<uint, List<RoomUser>>());
            Set(room, "_wiredComponent", new WiredComponent(room, TestLogging.Logger, TimeProvider.System, TestRoomSettings.Empty, TestWiredRoomSettingsFactory.Instance, TestWiredConfigurationStore.Instance, TestWiredDatabase.Instance, TestWiredRewardService.Instance, TestBotManagementStore.Instance, TestWiredClients.Empty, TestGroupManager.Empty, TestWiredDefinitions.Unused, TestWiredCommands.Unused, TestWiredAccess.Unused, TestItemRuntime.Travel));
            initialize?.Invoke(room);
        }
        public void Initiated() { }
    }
    private static void Set(Room room, string field, object? value) =>
        typeof(Room).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(room, value);
}
