using System.Data.Common;
using Dapper;
using Microsoft.Extensions.Logging.Abstractions;
using MySqlConnector;
using Plus.Communication.Packets.Outgoing;
using Plus.Core.Settings;
using Plus.Database;
using Plus.Database.Migrator;
using Plus.HabboHotel.Achievements;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.DataFormat;
using Plus.HabboHotel.Items.Wired;
using Plus.HabboHotel.Moderation;
using Plus.HabboHotel.Navigator;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Quests;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.Chat.Filter;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.Authentication;
using Plus.HabboHotel.Users.Inventory;
using Plus.HabboHotel.Users.Inventory.Furniture;
using Plus.Plugin.Protocol;
using Plus.Plugins;
using Xunit;

namespace Plus.Tests;

// The hotel side of the rooms API of plugins. Player 7 owns room 42 and is in it, player 8 exists offline, and room 99 does not exist.
public partial class PlacedFurniRoomTests
{
    private const string NoSuchFurni = "The player has no furni with this definition in the inventory.";

    private IPluginEnvironment RoomsBridge(IRoomItemPlacementService? placement = null, IRoomItemPickupService? pickup = null, IRoomCreationService? creation = null,
        IRoomCopyService? copier = null, IRoomOwnerService? owners = null, IItemDataManager? items = null) =>
        new HotelPluginEnvironment(HotelCommands(), Proxy<IGameClientManager>((method, args) => method == "GetClientByUserId" && (int)args[0]! == 7 ? _client : null),
            new BridgeValues(), new BridgeValues(), NullLoggerFactory.Instance, users: Proxy<IModeratorUserLookup>((method, args) => method switch
            {
                "GetById" => (int)args[0]! == 7 ? _client.GetHabbo() : null,
                "GetUsername" => (int)args[0]! switch { 7 => "owner", 8 => "offline", _ => null },
                _ => throw new InvalidOperationException(method),
            }))
        {
            Rooms = RoomsManager(),
            RoomData = Proxy<IRoomDataLoader>((method, args) =>
            {
                Assert.Equal(nameof(IRoomDataLoader.TryGetData), method);
                args[1] = (uint)args[0]! == RoomId ? _room.Data : null;

                return (uint)args[0]! == RoomId;
            }),
            Placement = placement ?? RoomsPlacement(),
            Pickup = pickup ?? RoomsPickup([]),
            Creation = creation,
            Copier = copier,
            Owners = owners,
            Items = items,
        };

    /// <summary>Room 42 is loaded. A new room from a creation gets the id 81.</summary>
    private IRoomManager RoomsManager(List<(RoomOwner Owner, string Name, string Model)>? created = null) => Proxy<IRoomManager>((method, args) =>
    {
        switch (method) {
            case nameof(IRoomManager.TryGetRoom) or nameof(IRoomManager.TryLoadRoom):
                args[1] = (uint)args[0]! == RoomId ? _room : null;

                return (uint)args[0]! == RoomId;
            case nameof(IRoomManager.TryGetModel):
                args[1] = (string)args[0]! == "model_a" ? RoomsModel : null;

                return (string)args[0]! == "model_a";
            case nameof(IRoomManager.CreateRoom) when args[0] is RoomOwner owner:
                created?.Add((owner, (string)args[1]!, ((RoomModel)args[6]!).Id));

                return CreatedRoom(81);
            case nameof(IRoomManager.GetRooms):
                return new List<Room> { _room };
            default:
                throw new InvalidOperationException(method);
        }
    });

    private static readonly RoomModel RoomsModel = new("model_a", 0, 0, 0, 0, "0", 0, 0, false);

    private static RoomData CreatedRoom(uint id) => new(id, "made", RoomsModel.Id, "owner", 7, "", 0, "public", "open", 0, 20, 17, "", "", "0.0", "0.0", true, true, false, false, 0, 0, "0.0",
        1, 1, 1, 1, 1, 1, 1, 8, 1, true, true, true, true, true, true, true, 0, 0, true, RoomsModel);

    private RoomItemPlacementService RoomsPlacement(List<string>? progress = null) => new(Proxy<ISettingsManager>((_, _) => "500"),
        Proxy<IAchievementManager>((method, _) => { progress?.Add(method); return null; }),
        Proxy<IRewardTrackManager>((method, _) => { progress?.Add(method); return null; }),
        Proxy<IQuestManager>((method, _) => { progress?.Add(method); return null; }), TestLogging.For<RoomItemPlacementService>());

    private RoomItemPickupService RoomsPickup(List<string> progress) => new(Proxy<IGameClientManager>((_, _) => null),
        Proxy<IQuestManager>((method, _) => { progress.Add(method); return null; }), new RoomItemPickupStore(_database));

    private static ItemDefinition RoomsDefinition(uint id, int modes = 2, ItemType type = ItemType.Floor) => new()
    {
        Id = id,
        Type = type,
        SpriteId = (int)id,
        Height = 0.5,
        Modes = modes,
        Stackable = true,
        ItemName = $"furni{id}",
        PublicName = "",
        VendingIds = [],
        AdjustableHeights = [],
    };

    private void RoomsInventory(params InventoryItem[] items) =>
        _client.GetHabbo().Inventory = new InventoryComponent { Furniture = new FurnitureInventoryComponent(items.Where(item => item.IsFloorItem), items.Where(item => item.IsWallItem)) };

    private static InventoryItem Owned(uint id, ItemDefinition definition, string state = "0") =>
        new() { Id = id, OwnerId = 7, Definition = definition, ExtraData = new LegacyDataFormat { Data = state } };

    [Fact]
    public async Task APluginFindsARoomByIdLoadedOrNot()
    {
        _room.Name = "Lobby";
        var bridge = RoomsBridge();

        Assert.Equal(new RoomRow(42, "Lobby", 7, "owner"), await bridge.FindRoomAsync(42));
        Assert.Null(await bridge.FindRoomAsync(99));
    }

    [Fact]
    public async Task ASnapshotReadsTheTilesAvatarsFurniAndTeamsOfALoadedRoom()
    {
        _room.Name = "Lobby";
        Viewer(3, 3);
        var chair = Add(30, 1, 1, height: 1, stackable: false);
        chair.Definition.Id = 120;
        chair.Definition.ItemName = "chair";
        chair.ExtraData = new LegacyDataFormat { Data = "1" };
        var bridge = RoomsBridge();

        var room = (await bridge.SnapshotRoomAsync(42))!.Value;

        Assert.Equal(new RoomRow(42, "Lobby", 7, "owner"), room.Room);
        Assert.Equal((4, 4, 16), (room.Width, room.Length, room.Tiles.Length));
        Assert.Equal(new TileRow(0, 0, 0, true), room.Tiles.Single(tile => (tile.X, tile.Y) == (0, 0)));
        Assert.False(room.Tiles.Single(tile => (tile.X, tile.Y) == (1, 1)).Walkable);
        var avatar = Assert.Single(room.Avatars);
        Assert.Equal((1, 7, "owner", 3, 3, false), (avatar.Id, avatar.PlayerId, avatar.Name, avatar.X, avatar.Y, avatar.IsBot));
        var furni = Assert.Single(room.Furni);
        Assert.Equal((30, 120, "chair", 1, 1, "1", 7), (furni.Id, furni.DefinitionId, furni.ItemName, furni.X, furni.Y, furni.State, furni.OwnerId));
        Assert.False(room.GameRunning);
        Assert.Equal([1, 2, 3, 4], room.Teams.Select(team => (int)team.Team));
        Assert.Null(await bridge.SnapshotRoomAsync(99));
    }

    [Fact]
    public async Task APluginPlacesFurniFromTheInventoryWithoutAskingPluginsAndSaysWhatWasNotPlaced()
    {
        var events = AskedAbout(PluginHookType.FurniPlacing);
        events.Answer = _ => new(true, "No.");
        var chair = RoomsDefinition(120);
        var poster = RoomsDefinition(122, type: ItemType.Wall);
        RoomsInventory(Owned(60, chair), Owned(61, chair), Owned(62, poster));
        var progress = new List<string>();
        var bridge = RoomsBridge(RoomsPlacement(progress));
        ClearPackets();

        var (outcome, answer) = await bridge.PlaceFurniAsync(new(42, 7,
            [new(120, 1, 1, 0, "", false, 0), new(121, 2, 2, 0, "", false, 0), new(120, 2, 1, 2, "1", true, 0.5), new(122, 0, 0, 0, "", false, 0)]));

        Assert.Equal(CallStatus.Ok, outcome.Status);
        Assert.Equal(2, answer.Done);
        Assert.Equal([new BatchFailure(1, NoSuchFurni), new BatchFailure(3, "A wall furni has no tile, so a plugin cannot place or move it.")], answer.Failures);
        var placed = _room.GetRoomItemHandler().GetFloor.OrderBy(item => item.GetX).ToList();
        Assert.Equal([60u, 61u], placed.Select(item => item.Id).Order());
        Assert.Equal((1, 1, 0, 0.0), (placed[0].GetX, placed[0].GetY, placed[0].Rotation, placed[0].GetZ));
        Assert.Equal((2, 1, 2, 0.5, "1"), (placed[1].GetX, placed[1].GetY, placed[1].Rotation, placed[1].GetZ, placed[1].LegacyDataString));
        Assert.Equal([62u], _client.GetHabbo().Inventory!.Furniture.AllItems.Select(item => item.Id));
        Assert.Empty(events.Seen);
        Assert.Empty(progress);
        Assert.DoesNotContain(ServerPacketHeader.RoomNotificationComposer, _client.Sent);
    }

    [Theory]
    [InlineData("0", "1", true, "1")]
    [InlineData("0", "2", false, "")]
    [InlineData("0", "on", false, "")]
    [InlineData("0", "-1", false, "")]
    [InlineData("abc", "1", false, "")]
    [InlineData("abc", "", true, "abc")]
    public async Task APlacedFurniTakesOnlyANumberStateThatItHas(string inInventory, string asked, bool placed, string state)
    {
        RoomsInventory(Owned(60, RoomsDefinition(120), inInventory));

        var (_, answer) = await RoomsBridge().PlaceFurniAsync(new(42, 7, [new(120, 1, 1, 0, asked, false, 0)]));

        BatchFailure[] failures = placed ? [] : [new(0, "The state must be a number state of the furni, and the furni in the inventory must have a number state.")];
        Assert.Equal(placed ? 1 : 0, answer.Done);
        Assert.Equal(failures, answer.Failures);
        Assert.Equal(placed ? state : null, _room.GetRoomItemHandler().GetItem(60)?.LegacyDataString);
    }

    [Fact]
    public async Task ABatchNeedsALoadedRoomAndThePlayerInIt()
    {
        RoomsInventory(Owned(60, RoomsDefinition(120)));
        var bridge = RoomsBridge();
        FurniPlaceRow[] chair = [new(120, 1, 1, 0, "", false, 0)];

        Assert.Equal(CallStatus.NotFound, (await bridge.PlaceFurniAsync(new(99, 7, chair))).Outcome.Status);
        Assert.Equal(CallStatus.NotFound, (await bridge.PlaceFurniAsync(new(42, 8, chair))).Outcome.Status);
        _client.GetHabbo().CurrentRoom = null;
        Assert.Equal(new CallOutcome(CallStatus.Invalid, "The player is not in this room."), (await bridge.PlaceFurniAsync(new(42, 7, chair))).Outcome);
        Assert.Equal(CallStatus.NotFound, (await bridge.MoveFurniAsync(new(99, 7, [new(30, 1, 1, 0)]))).Outcome.Status);
        Assert.Equal(CallStatus.NotFound, (await bridge.PickUpFurniAsync(new(42, 8, [30]))).Outcome.Status);

        Assert.Empty(_room.GetRoomItemHandler().GetWallAndFloor);
    }

    [Fact]
    public async Task APlayerWhoLeavesDuringABatchKeepsTheRestAndTheAnswerSaysExactlyWhatWasPlaced()
    {
        var chair = RoomsDefinition(120);
        RoomsInventory(Owned(60, chair), Owned(61, chair), Owned(62, chair));
        var placement = new WatchedPlacement(RoomsPlacement(), placed =>
        {
            if (placed == 1) {
                _client.GetHabbo().CurrentRoom = null;
            }
        });

        var (outcome, answer) = await RoomsBridge(placement).PlaceFurniAsync(new(42, 7, [.. Enumerable.Repeat(new FurniPlaceRow(120, 1, 1, 0, "", false, 0), 3)]));

        Assert.Equal(CallStatus.Ok, outcome.Status);
        Assert.Equal(1, answer.Done);
        Assert.Equal([new BatchFailure(1, "The player is not in this room."), new BatchFailure(2, "The player is not in this room.")], answer.Failures);
        Assert.Single(_room.GetRoomItemHandler().GetFloor);
        Assert.Equal(2, _client.GetHabbo().Inventory!.Furniture.AllItems.Count());
    }

    /// <summary>Holds the room on another thread, as a room that hangs does.</summary>
    private async Task WhileTheRoomHangs(Func<Task> work)
    {
        using var held = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var hang = Task.Factory.StartNew(() =>
        {
            lock (_room.NavigationSync) {
                held.Set();
                release.Wait();
            }
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

        try {
            Assert.True(held.Wait(TimeSpan.FromSeconds(10)));
            await work();
        }
        finally {
            release.Set();
            await hang;
        }
    }

    [Fact]
    public async Task WorkFromOutsideDoesNotWaitWithoutEndForARoomThatHangs()
    {
        var ran = 0;

        await WhileTheRoomHangs(async () =>
        {
            var busy = Task.Run(() => _room.RunOutsidePass(() => ran++)).WaitAsync(TimeSpan.FromSeconds(9));
            await Assert.ThrowsAsync<RoomBusyException>(() => busy);
        });

        Assert.Equal(0, ran);
        _room.RunOutsidePass(() => ran++);
        Assert.Equal(1, ran);
        Assert.False(Monitor.IsEntered(_room.NavigationSync));
    }

    [Theory]
    [InlineData("snapshot")]
    [InlineData("effect")]
    [InlineData("orders")]
    [InlineData("removal")]
    [InlineData("removal everywhere")]
    [InlineData("wired boxes")]
    [InlineData("balls")]
    public async Task ACallOfAPluginDoesNotWaitWithoutEndForARoomThatHangs(string call)
    {
        Viewer();
        var bridge = RoomsBridge();

        await WhileTheRoomHangs(async () =>
        {
            var answer = Task.Run(async () =>
            {
                switch (call) {
                    case "snapshot":
                        await bridge.SnapshotRoomAsync(42);
                        break;
                    case "effect":
                        await bridge.ShowEffectAsync(7, 1);
                        break;
                    case "orders":
                        await bridge.OrderTemporaryAvatarsAsync("levels", new(42, [new(1, false, 0, 0, "hi")]));
                        break;
                    case "removal":
                        await bridge.RemoveTemporaryAvatarsAsync("levels", 42, []);
                        break;
                    case "removal everywhere":
                        await bridge.RemoveAllTemporaryAvatarsAsync("levels");
                        break;
                    case "wired boxes":
                        bridge.WiredBoxesAdded(["levels_box"]);
                        break;
                    case "balls":
                        bridge.FurniAdded(["levels_ball"]);
                        break;
                }
            }).WaitAsync(TimeSpan.FromSeconds(9));

            if (call is "wired boxes" or "balls" or "removal everywhere") {
                await answer;
            }
            else {
                await Assert.ThrowsAsync<RoomBusyException>(() => answer);
            }
        });
    }

    [Fact]
    public async Task ABatchForARoomThatHangsStopsAtOnceAndNamesTheRest()
    {
        RoomsInventory([.. Enumerable.Range(60, 3).Select(id => Owned((uint)id, RoomsDefinition(120)))]);
        Viewer();
        var bridge = RoomsBridge(RoomsPlacement());

        await WhileTheRoomHangs(async () =>
        {
            var (outcome, answer) = await Task.Run(() => bridge.PlaceFurniAsync(new(42, 7, [.. Enumerable.Range(0, 3).Select(x => new FurniPlaceRow(120, x, 1, 0, "", false, 0))]))).WaitAsync(TimeSpan.FromSeconds(9));

            Assert.Equal((CallStatus.Ok, 0), (outcome.Status, answer.Done));
            Assert.Equal(Enumerable.Range(0, 3).Select(index => new BatchFailure(index, "The room is busy. Try again in a moment.")), answer.Failures);
        });
    }

    [Fact]
    public async Task EachFurniOfABatchHasItsOwnRoomPassSoTheRoomRunsBetweenThem()
    {
        var chair = RoomsDefinition(120);
        RoomsInventory([.. Enumerable.Range(60, 20).Select(id => Owned((uint)id, chair))]);
        var onRoomPass = true;
        var started = 0;
        var startedWhenTheRoomRan = -1;
        Thread? room = null;
        var placement = new WatchedPlacement(RoomsPlacement(), _ =>
        {
            onRoomPass &= Monitor.IsEntered(_room.NavigationSync);

            if (Interlocked.Increment(ref started) == 1) {
                // The other work of the room keeps trying to take the room. It does not sleep while it waits,
                // so on a busy machine it still gets the short time between two furni.
                room = new Thread(() =>
                {
                    var since = System.Diagnostics.Stopwatch.GetTimestamp();

                    while (Volatile.Read(ref started) < 20 && System.Diagnostics.Stopwatch.GetElapsedTime(since) < TimeSpan.FromSeconds(10)) {
                        if (!Monitor.TryEnter(_room.NavigationSync)) {
                            Thread.SpinWait(20);

                            continue;
                        }

                        try {
                            startedWhenTheRoomRan = Volatile.Read(ref started);

                            return;
                        }
                        finally {
                            Monitor.Exit(_room.NavigationSync);
                        }
                    }
                });
                room.Start();
            }
        });

        // The batch gives the room away between two furni. This context makes that moment long enough to see on a busy machine.
        var context = SynchronizationContext.Current;
        Task<(CallOutcome Outcome, BatchAnswer Answer)> batch;
        SynchronizationContext.SetSynchronizationContext(new PausedContext());

        try {
            batch = RoomsBridge(placement).PlaceFurniAsync(new(42, 7, [.. Enumerable.Repeat(new FurniPlaceRow(120, 1, 1, 0, "", false, 0), 20)]));
        }
        finally {
            SynchronizationContext.SetSynchronizationContext(context);
        }

        var (_, answer) = await batch;
        Assert.True(room!.Join(TimeSpan.FromSeconds(10)));

        Assert.Equal(20, answer.Done);
        Assert.True(onRoomPass);
        Assert.InRange(startedWhenTheRoomRan, 1, 19);
    }

    /// <summary>Runs what waits for it on a thread of its own, after a short pause.</summary>
    private sealed class PausedContext : SynchronizationContext
    {
        public override void Post(SendOrPostCallback callback, object? state) => new Thread(() =>
        {
            Thread.Sleep(15);
            SetSynchronizationContext(this);
            callback(state);
        })
        { IsBackground = true }.Start();
    }

    [Fact]
    public async Task APluginMovesFurniWithoutAskingPluginsAndSaysWhichFurniDidNotMove()
    {
        var placed = (await Drop(30, 1, 1, InteractionType.None))!;
        var events = AskedAbout(PluginHookType.FurniMoving);
        events.Answer = _ => new(true, "No.");
        events.Forget();
        var progress = new List<string>();
        ClearPackets();

        var (outcome, answer) = await RoomsBridge(RoomsPlacement(progress)).MoveFurniAsync(new(42, 7, [new(30, 2, 1, 2), new(99, 0, 0, 0), new(30, 9, 9, 0)]));

        Assert.Equal(CallStatus.Ok, outcome.Status);
        Assert.Equal(1, answer.Done);
        Assert.Equal([new BatchFailure(1, "The furni is not in this room."), new BatchFailure(2, "The furni does not fit there.")], answer.Failures);
        Assert.Equal((2, 1, 2), (placed.GetX, placed.GetY, placed.Rotation));
        Assert.Empty(events.Seen);
        Assert.Empty(progress);
        Assert.DoesNotContain(ServerPacketHeader.RoomNotificationComposer, _client.Sent);
    }

    [Fact]
    public async Task APluginCannotMoveAWallFurniOntoTheFloor()
    {
        Viewer();
        var poster = Furni(31, InteractionType.None, WiredBoxType.None, ItemType.Wall);
        poster.WallCoordinates = ":w=1,1 l=0,0 l";
        Assert.True(_room.GetRoomItemHandler().SetWallItem(_client, poster));

        var (outcome, answer) = await RoomsBridge(RoomsPlacement()).MoveFurniAsync(new(42, 7, [new(31, 2, 2, 0)]));

        Assert.Equal(CallStatus.Ok, outcome.Status);
        Assert.Equal([new BatchFailure(0, "A wall furni has no tile, so a plugin cannot place or move it.")], answer.Failures);
        Assert.Equal(":w=1,1 l=0,0 l", poster.WallCoordinates);
        Assert.Empty(_room.GetGameMap().GetCoordinatedItems(new(2, 2)));
    }

    [Fact]
    public async Task APluginPicksFurniUpIntoTheInventoryWithoutTellingPlugins()
    {
        await Drop(30, 1, 1, InteractionType.None);
        var events = OwnerOnlineForPlugins();
        var progress = new List<string>();

        var (outcome, answer) = await RoomsBridge(pickup: RoomsPickup(progress)).PickUpFurniAsync(new(42, 7, [30, 31]));

        Assert.Equal(CallStatus.Ok, outcome.Status);
        Assert.Equal(1, answer.Done);
        Assert.Equal([new BatchFailure(1, "The furni is not in this room.")], answer.Failures);
        Assert.Null(_room.GetRoomItemHandler().GetItem(30));
        Assert.NotNull(_client.GetHabbo().Inventory!.Furniture.GetItem(30));
        Assert.Empty(events.Seen);
        Assert.Empty(progress);
    }

    [Fact]
    public async Task APluginCreatesARoomWithTheChecksOfRoomCreation()
    {
        var created = new List<(RoomOwner Owner, string Name, string Model)>();
        var progress = new List<string>();
        var rooms = 0;
        var creation = new RoomCreationService(
            Proxy<IRoomDataLoader>((method, args) => method == nameof(IRoomDataLoader.GetRoomsDataByOwnerSortByName)
                ? Enumerable.Range(1, rooms).Select(id => CreatedRoom((uint)id)).ToList()
                : throw new InvalidOperationException(method)),
            RoomsManager(created), Proxy<ISettingsManager>((method, args) => method == nameof(ISettingsManager.GetOptionalValue) && ((string)args[0]!).Contains("rooms") ? "2" : null),
            Proxy<INavigatorManager>((_, _) => false),
            Proxy<IWordFilterManager>((method, args) => (string)args[0]! == "darn" ? "**" : args[0]),
            Proxy<IRewardTrackManager>((method, _) => { progress.Add(method); return null; }), new AccountSessionGate());
        var bridge = RoomsBridge(creation: creation);
        ClearPackets();

        Assert.Equal((CallStatus.Ok, 81), Simple(await bridge.CreateRoomAsync(new(7, "Sunny", "model_a"))));
        Assert.Equal((CallStatus.Ok, 81), Simple(await bridge.CreateRoomAsync(new(8, "Shady", "model_a"))));
        Assert.Equal((CallStatus.NotFound, 0), Simple(await bridge.CreateRoomAsync(new(9, "Nobody", "model_a"))));
        Assert.Equal(new CallOutcome(CallStatus.Invalid, "After the word filter, a room name must still have 3 to 25 characters."), (await bridge.CreateRoomAsync(new(7, "darn", "model_a"))).Outcome);
        Assert.Equal(new CallOutcome(CallStatus.Invalid, "The hotel has no room model with this name that the owner may use."), (await bridge.CreateRoomAsync(new(7, "Sunny", "model_x"))).Outcome);
        rooms = 2;
        Assert.Equal(new CallOutcome(CallStatus.Invalid, "The player has as many rooms as they may have."), (await bridge.CreateRoomAsync(new(7, "Sunny", "model_a"))).Outcome);

        Assert.Equal([(7, "owner", "Sunny", "model_a"), (8, "offline", "Shady", "model_a")], created.Select(room => (room.Owner.Id, room.Owner.Name, room.Name, room.Model)));
        Assert.Empty(_client.Sent);
        Assert.Empty(progress);
    }

    private static (CallStatus, int) Simple((CallOutcome Outcome, int RoomId) result) => (result.Outcome.Status, result.RoomId);

    [Theory]
    [InlineData(false, 2, 3)]
    [InlineData(true, 4, 1)]
    public async Task ACopyCreatesTheRoomForTheNewOwnerAndLeavesOutTheFurniThatTheRulesSay(bool keepValuables, int copied, int leftOut)
    {
        _room.ModelName = "model_a";
        _room.Data.Description = "A room";
        _room.Data.Wallpaper = "1.1";
        Add(30, 0, 0).Definition.Id = 120;
        var gold = Add(31, 1, 0, type: InteractionType.Exchange);
        gold.Definition.ItemName = "CF_50_goldbar";
        var limited = Add(32, 2, 0);
        limited.UniqueNumber = 5;
        Add(33, 3, 0, type: InteractionType.Trophy);
        var poster = Furni(34, InteractionType.None, WiredBoxType.None, ItemType.Wall);
        Assert.True(_room.GetRoomItemHandler().SetWallItem(_client, poster));
        var requests = new List<(RoomOwner Owner, RoomCreationRequest Request, RoomDecor? Decor)>();
        var creation = Proxy<IRoomCreationService>((method, args) =>
        {
            Assert.Equal(nameof(IRoomCreationService.CreateFor), method);
            requests.Add(((RoomOwner)args[0]!, (RoomCreationRequest)args[1]!, (RoomDecor?)args[2]));

            return Task.FromResult(new RoomCreationResult(RoomCreationRefusal.None, CreatedRoom(81), 0));
        });
        var made = new List<uint>();
        var items = Proxy<IItemFactory>((method, args) =>
        {
            Assert.Equal(nameof(IItemFactory.CreateMultipleItems), method);
            var definition = (ItemDefinition)args[2]!;
            Assert.Equal((8, 1), ((int)args[3]!, (int)args[5]!));
            made.Add(1000 + (uint)made.Count);

            return new List<Item> { new() { Id = made[^1], OwnerId = 8, Definition = definition } };
        });
        var writes = new List<string>();
        var bridge = RoomsBridge(copier: new RoomCopyService(RoomsManager(), creation, items, RecordingDatabase(writes)));

        var (outcome, answer) = await bridge.CopyRoomAsync(new(42, 8, "Copy", true), keepValuables);

        Assert.Equal(CallStatus.Ok, outcome.Status);
        Assert.Equal(new RoomCopyAnswer(81, copied, leftOut), answer);
        var (owner, request, decor) = Assert.Single(requests);
        Assert.Equal((8, "offline"), (owner.Id, owner.Name));
        Assert.Equal(("Copy", "A room", "model_a"), (request.Name, request.Description, request.ModelName));
        Assert.Equal("1.1", decor!.Wallpaper);
        Assert.Equal(copied, made.Count);
        Assert.Equal(copied, writes.Count(sql => sql.StartsWith("UPDATE items SET room_id", StringComparison.Ordinal) && sql.Contains("@roomId=81")));
    }

    [Fact]
    public async Task ACopyWithoutFurniOrOfARoomThatIsNotThereCopiesNoFurni()
    {
        _room.ModelName = "model_a";
        Add(30, 0, 0);
        var creation = Proxy<IRoomCreationService>((_, _) => Task.FromResult(new RoomCreationResult(RoomCreationRefusal.None, CreatedRoom(81), 0)));
        var items = Proxy<IItemFactory>((method, _) => throw new InvalidOperationException(method));
        var bridge = RoomsBridge(copier: new RoomCopyService(RoomsManager(), creation, items, RecordingDatabase([])));

        Assert.Equal((CallStatus.Ok, new RoomCopyAnswer(81, 0, 0)), Simple(await bridge.CopyRoomAsync(new(42, 8, "Copy", false), false)));
        Assert.Equal(CallStatus.NotFound, (await bridge.CopyRoomAsync(new(99, 8, "Copy", true), false)).Outcome.Status);
        Assert.Equal(CallStatus.NotFound, (await bridge.CopyRoomAsync(new(42, 9, "Copy", true), false)).Outcome.Status);
    }

    private static (CallStatus, RoomCopyAnswer) Simple((CallOutcome Outcome, RoomCopyAnswer Answer) result) => (result.Outcome.Status, result.Answer);

    [Fact]
    public async Task ACopyLeavesOutTheWiredBoxesBecauseTheirSettingsNameFurniOfTheSource()
    {
        _room.ModelName = "model_a";
        Add(30, 0, 0);
        Add(31, 1, 0, type: InteractionType.WiredEffect);
        Add(32, 2, 0, type: InteractionType.WiredTrigger);
        var creation = Proxy<IRoomCreationService>((_, _) => Task.FromResult(new RoomCreationResult(RoomCreationRefusal.None, CreatedRoom(81), 0)));
        var made = new List<uint>();
        var items = Proxy<IItemFactory>((_, args) =>
        {
            made.Add(1000 + (uint)made.Count);

            return new List<Item> { new() { Id = made[^1], OwnerId = 8, Definition = (ItemDefinition)args[2]! } };
        });
        var bridge = RoomsBridge(copier: new RoomCopyService(RoomsManager(), creation, items, RecordingDatabase([])));

        Assert.Equal((CallStatus.Ok, new RoomCopyAnswer(81, 1, 2)), Simple(await bridge.CopyRoomAsync(new(42, 8, "Copy", true), false)));
        Assert.Single(made);
    }

    [Fact]
    public async Task ACopyWhoseFurniCannotBeWrittenRemovesTheNewRoomAgain()
    {
        _room.ModelName = "model_a";
        Add(30, 0, 0);
        var creation = Proxy<IRoomCreationService>((_, _) => Task.FromResult(new RoomCreationResult(RoomCreationRefusal.None, CreatedRoom(81), 0)));
        var items = Proxy<IItemFactory>((method, _) => throw new InvalidOperationException(method));
        var writes = new List<string>();
        var bridge = RoomsBridge(copier: new RoomCopyService(RoomsManager(), creation, items, RecordingDatabase(writes)));

        await Assert.ThrowsAnyAsync<Exception>(() => bridge.CopyRoomAsync(new(42, 8, "Copy", true), false));

        Assert.Contains(writes, sql => sql.StartsWith("DELETE FROM rooms", StringComparison.Ordinal) && sql.Contains("=81"));
    }

    [FoundationSchemaDatabaseFact]
    public async Task ACopyOfARoomWithAFloorPlanOfItsOwnGetsAFloorPlanOfItsOwn()
    {
        var server = Environment.GetEnvironmentVariable("ROOM_COMPONENT_DATABASE")!;
        var schema = "room_copy_tests_" + Guid.NewGuid().ToString("N");

        using (var admin = new MySqlConnection(server)) {
            admin.Execute($"CREATE DATABASE `{schema}` CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci");
        }

        try {
            var connection = new MySqlConnectionStringBuilder(server) { Database = schema }.ConnectionString;
            using var setup = new MySqlConnection(connection);
            setup.Open();
            setup.Execute("SET FOREIGN_KEY_CHECKS=0");

            foreach (var create in SqlScript.Split(File.ReadAllText(HabbiconPacketTests.Repo("Database/FreshInstall.sql")))
                         .Where(statement => statement.TrimStart().StartsWith("CREATE TABLE `rooms`", StringComparison.Ordinal)
                             || statement.TrimStart().StartsWith("CREATE TABLE `room_models`", StringComparison.Ordinal))) {
                setup.Execute(create);
            }

            setup.Execute("INSERT INTO room_models (id, door_x, door_y, door_z, door_dir, heightmap, custom, wall_height) VALUES "
                + "('model_bc_42', 1, 2, 0.5, 4, 'xx0\r000', 1, 3), ('model_a', 0, 0, 0, 2, '0', 0, -1)");
            setup.Execute("INSERT INTO rooms (id, caption, owner, model_name) VALUES (42, 'Source', 7, 'model_bc_42')");
            var next = 80u;
            var creation = Proxy<IRoomCreationService>((_, args) =>
            {
                var request = (RoomCreationRequest)args[1]!;
                var id = ++next;
                setup.Execute("INSERT INTO rooms (id, caption, owner, model_name) VALUES (@id, @name, 8, @model)", new { id, name = request.Name, model = request.ModelName });

                return Task.FromResult(new RoomCreationResult(RoomCreationRefusal.None, CreatedRoom(id), 0));
            });
            var database = new BridgeDatabase(connection);
            var copier = new RoomCopyService(RoomsManager(), creation, Proxy<IItemFactory>((method, _) => throw new InvalidOperationException(method)), database);
            var owner = new RoomOwner(8, "offline", 1, UserAccess.Empty);

            _room.ModelName = "model_bc_42";
            Assert.Equal(81u, (await copier.Copy(42, owner, "Copy", false, false)).Created.Room!.Id);

            Assert.Equal("model_bc_81", setup.QuerySingle<string>("SELECT model_name FROM rooms WHERE id = 81"));
            Assert.Equal((1, 2, 0.5, 4, "xx0\r000", true, 3), setup.QuerySingle<(int, int, double, int, string, bool, int)>(
                "SELECT door_x, door_y, door_z, door_dir, heightmap, custom, wall_height FROM room_models WHERE id = 'model_bc_81'"));

            new FloorPlanStore(database).Save(42, "model_bc_42", new(true, null, "000\r000", 0, 0, 0, 2, 0, 0, 5, []));

            Assert.Equal("xx0\r000", setup.QuerySingle<string>("SELECT heightmap FROM room_models WHERE id = 'model_bc_81'"));

            _room.ModelName = "model_a";
            Assert.Equal(82u, (await copier.Copy(42, owner, "Plain", false, false)).Created.Room!.Id);

            Assert.Equal("model_a", setup.QuerySingle<string>("SELECT model_name FROM rooms WHERE id = 82"));
            Assert.Equal(0, setup.QuerySingle<int>("SELECT COUNT(*) FROM room_models WHERE id = 'model_bc_82'"));
        }
        finally {
            MySqlConnection.ClearAllPools();
            using var admin = new MySqlConnection(server);
            admin.Execute($"DROP DATABASE IF EXISTS `{schema}`");
        }
    }

    [Fact]
    public async Task ANewOwnerIsStoredAndThePlayersInTheRoomGetTheirNewRights()
    {
        Viewer();
        var writes = new List<string>();
        var bridge = RoomsBridge(owners: new RoomOwnerService(RecordingDatabase(writes), RoomsManager(), Proxy<IRoomDataLoader>((method, args) =>
        {
            args[1] = (uint)args[0]! == RoomId ? _room.Data : null;

            return (uint)args[0]! == RoomId;
        })));
        _room.GetRoomUserManager().GetRoomUserByHabbo(7)!.SetStatus("flatctrl", "4");
        ClearPackets();

        Assert.Equal(CallStatus.Ok, (await bridge.SetRoomOwnerAsync(new(42, 8))).Status);

        Assert.Equal((8, "offline"), (_room.OwnerId, _room.OwnerName));
        Assert.Contains(writes, sql => sql.StartsWith("UPDATE rooms SET owner", StringComparison.Ordinal) && sql.Contains("@ownerId=8"));
        Assert.Equal(0, ControllerLevelSentTo(_client));
        Assert.Equal(CallStatus.NotFound, (await bridge.SetRoomOwnerAsync(new(99, 8))).Status);
        Assert.Equal(CallStatus.NotFound, (await bridge.SetRoomOwnerAsync(new(42, 9))).Status);
        _room.Group = GroupWithAdmins();
        Assert.Equal(new CallOutcome(CallStatus.Invalid, "The room of a group keeps its owner."), await bridge.SetRoomOwnerAsync(new(42, 7)));
        Assert.Equal(8, _room.OwnerId);
    }

    [Fact]
    public async Task APlayerWhoIsOnlineIsSentToARoomThatExists()
    {
        _client.GetHabbo().CurrentRoom = null;
        _client.GetHabbo().Client = _client;
        var bridge = RoomsBridge();
        ClearPackets();

        Assert.Equal(CallStatus.Ok, (await bridge.SendPlayerAsync(new(7, 42))).Status);
        Assert.Equal([ServerPacketHeader.RoomForwardComposer], _client.Sent);
        Assert.Equal(CallStatus.NotFound, (await bridge.SendPlayerAsync(new(8, 42))).Status);
        Assert.Equal(CallStatus.NotFound, (await bridge.SendPlayerAsync(new(7, 99))).Status);
    }

    [Fact]
    public async Task TheFurniDirectoryReadsTheDefinitionsOfTheHotel()
    {
        var chair = new ItemDefinition
        {
            Id = 120,
            ItemName = "chair_basic",
            PublicName = "Chair",
            Type = ItemType.Floor,
            SpriteId = 1234,
            InteractionName = "default",
            Width = 1,
            Length = 2,
            Height = 1.5,
            Stackable = true,
            Walkable = false,
            IsSeat = true,
        };
        var poster = new ItemDefinition { Id = 121, ItemName = "poster", PublicName = "Poster", Type = ItemType.Wall, SpriteId = 7, InteractionName = "" };
        var bridge = RoomsBridge(items: Proxy<IItemDataManager>((method, args) => method switch
        {
            "get_Items" => new Dictionary<uint, ItemDefinition> { [120] = chair, [121] = poster },
            nameof(IItemDataManager.GetItemByName) => (string)args[0]! == "chair_basic" ? chair : null,
            _ => throw new InvalidOperationException(method),
        }));
        var row = new FurniDefinitionSnapshot(120, "chair_basic", "Chair", 0, 1234, "default", 1, 2, 1.5, true, false, true);

        Assert.Equal(row, (await bridge.FurniDefinitionAsync(120, ""))!.Value);
        Assert.Equal(row, (await bridge.FurniDefinitionAsync(0, "chair_basic"))!.Value);
        Assert.Equal((byte)1, (await bridge.FurniDefinitionAsync(121, ""))!.Value.Kind);
        Assert.Null(await bridge.FurniDefinitionAsync(999, ""));
        Assert.Null(await bridge.FurniDefinitionAsync(0, "nothing"));
    }

    [Fact]
    public void APluginTriggerFiresOnlyInALoadedRoomWithAnAvatarOfIt()
    {
        var bridge = RoomsBridge();

        Assert.Equal(CallStatus.Ok, bridge.FireWiredTrigger(42, "roomer_ping", 0, 0, 1));
        Assert.Equal(CallStatus.NotFound, bridge.FireWiredTrigger(99, "roomer_ping", 0, 0, 1));
        Assert.Equal(CallStatus.NotFound, bridge.FireWiredTrigger(42, "roomer_ping", 77, 0, 1));
    }

    /// <summary>A database that takes every write and keeps each statement with its values.</summary>
    private static IDatabase RecordingDatabase(List<string> writes) => Proxy<IDatabase>((method, _) => method == "Connection"
        ? new NoOpConnection(write: (sql, parameters) =>
        {
            lock (writes) {
                writes.Add(sql.Trim() + " " + string.Join(" ", parameters.Cast<DbParameter>().Select(parameter => $"@{parameter.ParameterName.TrimStart('@')}={parameter.Value}")));
            }
        })
        : throw new InvalidOperationException(method));

    /// <summary>The real placement, with a look at each furni that a plugin places, from inside the pass that places it.</summary>
    private sealed class WatchedPlacement(IRoomItemPlacementService inner, Action<int> placed) : IRoomItemPlacementService
    {
        private int _count;

        public void Place(Room room, GameClient session, string rawData) => inner.Place(room, session, rawData);

        public void Move(Room room, GameClient session, uint itemId, int x, int y, int rotation) => inner.Move(room, session, itemId, x, y, rotation);

        public void MoveWall(Room room, GameClient session, uint itemId, string location) => inner.MoveWall(room, session, itemId, location);

        public void PlaceSticky(Room room, GameClient session, uint itemId, string location) => inner.PlaceSticky(room, session, itemId, location);

        public FurniRefusal PlaceForPlugin(Room room, GameClient session, uint definitionId, int x, int y, int rotation, string state, double? height)
        {
            var refusal = inner.PlaceForPlugin(room, session, definitionId, x, y, rotation, state, height);
            placed(++_count);

            return refusal;
        }

        public FurniRefusal MoveForPlugin(Room room, GameClient session, uint itemId, int x, int y, int rotation, string state, double? height) =>
            inner.MoveForPlugin(room, session, itemId, x, y, rotation, state, height);
    }
}
