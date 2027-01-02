using System.Buffers.Binary;
using System.Reflection;
using System.Text;
using Plus.Communication.Packets.Incoming.Rooms.AI.Pets;
using Plus.Communication.Packets.Outgoing;
using Plus.Communication.Packets.Outgoing.Pets;
using Plus.HabboHotel.Achievements;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Quests;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.AI;
using Plus.HabboHotel.Rooms.AI.MonsterPlants;
using Plus.HabboHotel.Rooms.AI.Speech;
using Plus.HabboHotel.Rooms.PathFinding;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.Inventory;
using Plus.HabboHotel.Users.Inventory.Furniture;
using Xunit;

namespace Plus.Tests;

public sealed partial class MonsterPlantBreedingTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2040-01-01T00:00:00Z");

    private static readonly ItemDefinition Seed = new()
    {
        Id = 100,
        SpriteId = 4582,
        Type = ItemType.Floor,
        ItemName = "mnstr_seed",
        SpecialType = (int)FurniCategory.MonsterplantSeed
    };

    [Fact]
    public async Task TheOwnerBreedsTwoOwnGrownPlantsIntoOneSeed()
    {
        var world = World();

        await world.Request(0, 21, 22);

        var bred = Assert.Single(world.Store.Bred);
        Assert.Equal((21, false, 22, false, "mnstr_seed", 1, 1),
            (bred.First.PetId, bred.First.CanBreed, bred.Second.PetId, bred.Second.CanBreed, bred.Definition.ItemName, Assert.Single(bred.Seeds).Owner.Id, bred.Seeds[0].Rarity));
        Assert.Equal([(0, 2)], world.Genetics.Bred);
        Assert.False(world.Own.PetData!.Plant!.CanBreed);
        Assert.False(world.Other.PetData!.Plant!.CanBreed);
        Assert.Equal((0, Now.AddDays(2)), (world.Own.PetData.Plant.Rarity, world.Own.PetData.Plant.WellbeingUntil));
        Assert.NotNull(world.Client.GetHabbo().Inventory);
        var seed = Assert.Single(world.Client.GetHabbo().Inventory.Furniture.GetItems);
        Assert.Equal((900u, 1), (seed.Id, MonsterPlantSeedRarity.Of(seed.ExtraData)));
    }

    [Fact]
    public async Task BreedingSendsHabbosPacketsInHabbosOrder()
    {
        var world = World();

        await world.Request(0, 21, 22);

        uint[] watched = [ServerPacketHeader.FurniListNotificationComposer, ServerPacketHeader.FurniListAddComposer,
            ServerPacketHeader.PetStatusUpdateComposer, ServerPacketHeader.PetBreedingResultComposer, ServerPacketHeader.UserUpdateComposer, ServerPacketHeader.ChatComposer];
        Assert.Equal([ServerPacketHeader.FurniListNotificationComposer, ServerPacketHeader.FurniListAddComposer,
                ServerPacketHeader.PetStatusUpdateComposer, ServerPacketHeader.PetStatusUpdateComposer,
                ServerPacketHeader.PetBreedingResultComposer, ServerPacketHeader.UserUpdateComposer, ServerPacketHeader.ChatComposer, ServerPacketHeader.FurniListAddComposer],
            world.Sent.Select(p => p.Header).Where(watched.Contains));
        var seedUpdates = world.Sent.Where(p => p.Header == ServerPacketHeader.FurniListAddComposer).ToList();
        Assert.Equal(seedUpdates[0].Payload, seedUpdates[1].Payload);
        var statuses = world.Sent.Where(p => p.Header == ServerPacketHeader.PetStatusUpdateComposer).Select(p => p.Payload).ToList();
        Assert.Equal([(world.Own.VirtualId, 21), (world.Other.VirtualId, 22)], statuses.Select(p => (Int(p, 0), Int(p, 4))));
        Assert.All(statuses, p => Assert.Equal(new byte[] { 0, 0, 0, 0 }, p[8..12]));
        var result = world.Sent.Single(p => p.Header == ServerPacketHeader.PetBreedingResultComposer).Payload;
        Assert.Equal((900, 4582), (Int(result, 0), Int(result, 4)));
    }

    [Fact]
    public void TheBreedingResultHasHabbosLayout()
    {
        var packet = new HabbiconTestSupport.RecordingPacket();

        new PetBreedingResultComposer(new(929102647, 4582, "mnstr_seed", 1, "johndoe", 0, false), PetBreedingResultSeed.None).Compose(packet);

        Assert.Equal(new object[] { 929102647, 4582, "mnstr_seed", 1, "johndoe", 0, false, -1, -1, "", -1, "", -1, false }, packet.Writes);
    }

    [Fact]
    public async Task TheRequestingPlantCelebratesAndSpeaks()
    {
        var world = World();

        await world.Request(0, 21, 22);

        Assert.Contains("gst rev", Encoding.UTF8.GetString(world.Sent.Single(p => p.Header == ServerPacketHeader.UserUpdateComposer).Payload));
        Assert.False(world.Other.Statusses.ContainsKey("gst"));
        var chat = world.Sent.Single(p => p.Header == ServerPacketHeader.ChatComposer).Payload;
        Assert.Equal(world.Own.VirtualId, Int(chat, 0));
        Assert.Contains("Now I know how Pete Rose felt.", Encoding.UTF8.GetString(chat));
    }

    [Fact]
    public async Task BreedingProgressesTheBreederAchievementAndTheBreedTask()
    {
        var world = World();

        await world.Request(0, 21, 22);

        Assert.Equal([("ACH_MonsterPlantBreeder", 1), ("breed_monster_plant", 1)], world.Progress);
        Assert.Equal(2, world.Sent.Count(p => p.Header == ServerPacketHeader.FurniListAddComposer));
    }

    [Fact]
    public async Task AFailedBreedProgressesNothing()
    {
        var world = World();
        world.Store.Fail = true;

        await world.Request(0, 21, 22);
        world.Store.Fail = false;
        await world.Request(1, 21, 22);

        Assert.Empty(world.Progress);
    }

    [Fact]
    public async Task TheCelebrationLastsOneStatusUpdate()
    {
        var world = World();
        await world.Request(0, 21, 22);

        world.Room.GetRoomUserManager().SerializeStatusUpdates();

        var updates = world.Sent.Where(p => p.Header == ServerPacketHeader.UserUpdateComposer)
            .Select(p => Encoding.UTF8.GetString(p.Payload)).ToList();
        Assert.Collection(updates, gesture => Assert.Contains("gst rev", gesture), posture =>
        {
            Assert.Contains("std", posture);
            Assert.DoesNotContain("gst", posture);
        });
    }

    [Fact]
    public async Task APlantDoesNotRepeatItsNewStateOnTheNextTick()
    {
        var world = World();
        await world.Request(0, 21, 22);
        world.Sent.Clear();

        Assert.NotNull(world.Own.BotAi);
        world.Own.BotAi.OnTimerTick();
        Assert.NotNull(world.Other.BotAi);
        world.Other.BotAi.OnTimerTick();

        Assert.DoesNotContain(world.Sent, p => p.Header == ServerPacketHeader.PetStatusUpdateComposer);
    }

    [Theory]
    [InlineData("other owner")]
    [InlineData("other owner allows breeding")]
    [InlineData("not my plant")]
    [InlineData("same plant")]
    [InlineData("growing")]
    [InlineData("bred before")]
    [InlineData("dead")]
    [InlineData("unknown pet")]
    [InlineData("cancel")]
    [InlineData("accept")]
    public async Task AnInvalidRequestBreedsNothing(string scenario)
    {
        var world = World();
        var (state, own, other) = (0, 21, 22);

        switch (scenario) {
            case "other owner":
                world.Other.PetData!.OwnerId = 2;
                break;
            case "other owner allows breeding":
                world.Other.PetData!.OwnerId = 2;
                world.Other.PetData.Plant!.BreedingPermission = true;
                break;
            case "not my plant":
                world.Own.PetData!.OwnerId = 2;
                break;
            case "same plant":
                other = 21;
                break;
            case "growing":
                world.Other.PetData!.Plant = new MonsterPlant(22, 2, Now.AddHours(-1), Now.AddDays(1), true, false);
                break;
            case "bred before":
                world.Other.PetData!.Plant = new MonsterPlant(22, 2, Now.AddDays(-3), Now.AddDays(2), false, false);
                break;
            case "dead":
                world.Other.PetData!.Plant = new MonsterPlant(22, 2, Now.AddDays(-5), Now.AddSeconds(-1), true, false);
                break;
            case "unknown pet":
                other = 99;
                break;
            case "cancel":
                state = 1;
                break;
            case "accept":
                state = 2;
                break;
        }

        await world.Request(state, own, other);

        Assert.Empty(world.Store.Bred);
        Assert.NotNull(world.Client.GetHabbo().Inventory);
        Assert.NotNull(world.Client.GetHabbo().Inventory);
        Assert.Empty(world.Client.GetHabbo().Inventory.Furniture.GetItems);
        Assert.DoesNotContain(world.Sent, p => p.Header is ServerPacketHeader.PetBreedingResultComposer or ServerPacketHeader.PetStatusUpdateComposer);
    }

    [Fact]
    public async Task AFailedSaveKeepsBothPlantsBreedable()
    {
        var world = World();
        world.Store.Fail = true;

        await world.Request(0, 21, 22);

        Assert.Single(world.Store.Bred);
        Assert.True(world.Own.PetData!.Plant!.CanBreed);
        Assert.True(world.Other.PetData!.Plant!.CanBreed);
        Assert.NotNull(world.Client.GetHabbo().Inventory);
        Assert.NotNull(world.Client.GetHabbo().Inventory);
        Assert.Empty(world.Client.GetHabbo().Inventory.Furniture.GetItems);
        Assert.Empty(world.Sent);
    }

    [Fact]
    public async Task TreatingDuringBreedingKeepsTheNewWellbeingAndBreedingState()
    {
        var world = World();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        world.Store.BeforeBreed = () =>
        {
            started.SetResult();
            Assert.True(release.Wait(TimeSpan.FromSeconds(10)));
        };
        var breed = Task.Run(() => world.Request(0, 21, 22));
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var treating = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var treat = Task.Run(() =>
        {
            var achievements = CatalogSnapshotTestSupport.Proxy<IAchievementManager>((_, _) => true);
            var rewards = CatalogSnapshotTestSupport.Proxy<IRewardTrackManager>((_, _) => null);
            var service = new PetRespectService(achievements, null!, rewards, world.Store, new FixedClock());
            treating.SetResult();
            service.Respect(world.Room, world.Client, 21);
        });

        try {
            await treating.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await Task.WhenAny(treat, Task.Delay(250));
        }
        finally {
            release.Set();
        }

        await Task.WhenAll(breed, treat);
        Assert.Equal(Now + MonsterPlant.GrownMaxWellbeing, world.Own.PetData!.Plant!.WellbeingUntil);
        Assert.False(world.Own.PetData.Plant.CanBreed);
        Assert.False(Assert.Single(world.Store.Treated).CanBreed);
    }

    [Fact]
    public async Task ARepeatedRequestBreedsOnce()
    {
        var world = World();

        await world.Request(0, 21, 22);
        await world.Request(0, 21, 22);
        await world.Request(0, 22, 21);

        Assert.Single(world.Store.Bred);
    }

    [Fact]
    public async Task AnotherOwnersPlantBreedsAfterThatOwnerAcceptsAndBothGetASeed()
    {
        var world = World();
        var (friend, received) = world.AddFriend(allowsBreeding: true);

        await world.Request(0, 21, 22);

        Assert.Empty(world.Store.Bred);
        Assert.Equal([(3, 22, 21)], States(received));
        world.Sent.Clear();
        received.Clear();

        await world.Request(friend, 2, 22, 21);

        Assert.Equal([1, 2], Assert.Single(world.Store.Bred).Seeds.Select(seed => seed.Owner.Id));
        Assert.Equal([(2, 21, 22)], States(world.Sent));
        Assert.Equal([(2, 22, 21)], States(received));
        Assert.Equal(900u, Assert.Single(world.Client.GetHabbo().Inventory!.Furniture.GetItems).Id);
        Assert.Equal(901u, Assert.Single(friend.GetHabbo().Inventory!.Furniture.GetItems).Id);
        var result = world.Sent.Single(p => p.Header == ServerPacketHeader.PetBreedingResultComposer).Payload;
        Assert.Equal(result, received.Single(p => p.Header == ServerPacketHeader.PetBreedingResultComposer).Payload);
        Assert.False(world.Own.PetData!.Plant!.CanBreed);
        Assert.False(world.Other.PetData!.Plant!.CanBreed);
    }

    [Fact]
    public async Task AnotherOwnerIsNotAskedWithoutBreedingPermission()
    {
        var world = World();
        var (friend, received) = world.AddFriend(allowsBreeding: false);

        await world.Request(0, 21, 22);
        await world.Request(friend, 2, 22, 21);

        Assert.Empty(States(received));
        Assert.Empty(world.Store.Bred);
    }

    [Fact]
    public async Task TheAskerCannotAcceptForTheOtherOwner()
    {
        var world = World();
        world.AddFriend(allowsBreeding: true);

        await world.Request(0, 21, 22);
        await world.Request(2, 21, 22);
        await world.Request(2, 22, 21);

        Assert.Empty(world.Store.Bred);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EitherOwnerCanCancelAndTheOtherIsTold(bool askerCancels)
    {
        var world = World();
        var (friend, received) = world.AddFriend(allowsBreeding: true);
        await world.Request(0, 21, 22);
        received.Clear();

        await (askerCancels ? world.Request(1, 21, 22) : world.Request(friend, 1, 22, 21));

        Assert.Equal(askerCancels ? [(1, 22, 21)] : [], States(received));
        Assert.Equal(askerCancels ? [] : [(1, 21, 22)], States(world.Sent));
        await world.Request(friend, 2, 22, 21);
        Assert.Empty(world.Store.Bred);
    }

    [Fact]
    public async Task ARequestEndsWhenTheAskerLeavesTheRoom()
    {
        var world = World();
        var (friend, received) = world.AddFriend(allowsBreeding: true);
        await world.Request(0, 21, 22);
        received.Clear();
        world.Reenter(world.Client);

        await world.Request(friend, 2, 22, 21);

        Assert.Empty(world.Store.Bred);
        Assert.Equal([(1, 22, 21)], States(received));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheOwnerWhoStaysIsToldAtTheNextTickAndCanAskAgain(bool askerLeaves)
    {
        var world = World();
        var (friend, received) = world.AddFriend(allowsBreeding: true);
        await world.Request(0, 21, 22);
        received.Clear();
        world.Own.BotAi!.OnTimerTick();
        Assert.Empty(States(world.Sent));

        world.Reenter(askerLeaves ? world.Client : friend);
        world.Own.BotAi.OnTimerTick();
        world.Own.BotAi.OnTimerTick();

        Assert.Equal(askerLeaves ? [] : [(1, 21, 22)], States(world.Sent));
        Assert.Equal(askerLeaves ? [(1, 22, 21)] : [], States(received));
        received.Clear();
        await world.Request(0, 21, 22);
        Assert.Equal([(3, 22, 21)], States(received));
    }

    [Fact]
    public async Task AskingAnotherPlantCancelsTheEarlierRequest()
    {
        var world = World();
        var (friend, received) = world.AddFriend(allowsBreeding: true);
        var third = Deploy(world.Room, 23, "Viridis Third", 1, 2, 1);
        third.PetData!.OwnerId = 2;
        third.PetData.Plant!.BreedingPermission = true;
        await world.Request(0, 21, 22);
        received.Clear();

        await world.Request(0, 21, 23);

        Assert.Equal([(1, 22, 21), (3, 23, 21)], States(received));
        Assert.Empty(States(world.Sent));
        await world.Request(friend, 2, 22, 21);
        Assert.Empty(world.Store.Bred);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BreedingWithAnotherPlantCancelsTheOpenRequest(bool askingPlantBreeds)
    {
        var world = World();
        var (friend, received) = world.AddFriend(allowsBreeding: true);
        Deploy(world.Room, 23, "Viridis Third", 1, 2, 1).PetData!.OwnerId = askingPlantBreeds ? 1 : 2;
        await world.Request(0, 21, 22);
        received.Clear();

        await (askingPlantBreeds ? world.Request(0, 21, 23) : world.Request(friend, 0, 22, 23));
        world.Own.BotAi!.OnTimerTick();

        Assert.Single(world.Store.Bred);
        Assert.Equal([(1, 21, 22)], States(world.Sent));
        Assert.Equal([(1, 22, 21)], States(received));
    }

    [Fact]
    public async Task OneAnswerSettlesTheRequestsOfTwoOwnersWhoAskedEachOther()
    {
        var world = World();
        var (friend, received) = world.AddFriend(allowsBreeding: true);
        world.Own.PetData!.Plant!.BreedingPermission = true;
        await world.Request(0, 21, 22);
        await world.Request(friend, 0, 22, 21);
        world.Sent.Clear();
        received.Clear();

        await world.Request(friend, 2, 22, 21);
        world.Own.BotAi!.OnTimerTick();
        world.Other.BotAi!.OnTimerTick();

        Assert.Single(world.Store.Bred);
        Assert.Equal([(2, 21, 22)], States(world.Sent));
        Assert.Equal([(2, 22, 21)], States(received));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PickingUpEitherPlantCancelsTheRequest(bool askingPlantLeaves)
    {
        var world = World();
        var (_, received) = world.AddFriend(allowsBreeding: true);
        await world.Request(0, 21, 22);
        received.Clear();
        var asking = world.Own.BotAi!;

        world.Room.GetRoomUserManager().RemoveBot((askingPlantLeaves ? world.Own : world.Other).VirtualId, false);

        if (!askingPlantLeaves) {
            asking.OnTimerTick();
        }

        Assert.Equal([(1, 21, 22)], States(world.Sent));
        Assert.Equal([(1, 22, 21)], States(received));
    }

    [Fact]
    public async Task AnOwnerWhoLeavesWhileThePlantsAreSavedDoesNotStopTheResult()
    {
        var world = World();
        var (friend, received) = world.AddFriend(allowsBreeding: true);
        await world.Request(0, 21, 22);
        received.Clear();
        world.Store.BeforeBreed = () => world.Room.GetRoomUserManager().RemoveUserFromRoom(world.Client, false);

        await world.Request(friend, 2, 22, 21);

        Assert.Equal([(2, 22, 21)], States(received));
        Assert.Single(received, p => p.Header == ServerPacketHeader.PetBreedingResultComposer);
        Assert.Equal(901u, Assert.Single(friend.GetHabbo().Inventory!.Furniture.GetItems).Id);
        Assert.False(world.Own.PetData!.Plant!.CanBreed);
    }

    [Theory]
    [InlineData(0, 2, 0, 0)]
    [InlineData(0, 2, 2, 2)]
    [InlineData(4, 1, 0, 1)]
    [InlineData(4, 1, 3, 4)]
    [InlineData(3, 3, 0, 3)]
    public void ABredSeedHasARarityBetweenItsParents(int first, int second, int pick, int rarity)
    {
        var bounds = new List<int>();

        var bred = new MonsterPlantGenetics(max => { bounds.Add(max); return pick; }).BreedRarity(first, second);

        Assert.Equal(rarity, bred);
        Assert.Equal([Math.Abs(first - second) + 1], bounds);
    }

    private static IEnumerable<(int State, int OwnPetId, int OtherPetId)> States(IEnumerable<(uint Header, byte[] Payload)> packets) =>
        packets.Where(p => p.Header == ServerPacketHeader.PlantBreedingStateComposer).Select(p => (Int(p.Payload, 0), Int(p.Payload, 4), Int(p.Payload, 8)));

    private static int Int(byte[] payload, int offset) => BinaryPrimitives.ReadInt32BigEndian(payload.AsSpan(offset, 4));

    private static Fixture World()
    {
        var model = new RoomModel("breed-test", 0, 0, 0, 0, "00000\r00000\r00000", 0, 0, false);
        var room = new Room(new RoomData { Id = 42, Model = model }, [], TestLogging.Navigation, TestLogging.Logger, TestRoomAchievements.Unused, TestRoomOwners.Unused);
        Set(room, "_interactionClock", TimeProvider.System);
        Set(room, "_roomItemHandling", new RoomItemHandling(room, TestRoomItemStore.Instance, TestRoomItemMetadataStore.Instance, TestGameClientManager.Empty, TestLanguageManager.RoomItems, TestItemRuntime.Interactors, TestItemRuntime.Travel, TestItemRuntime.Rewards));
        Set(room, "_gamemap", new Gamemap(room, model, TestLogging.Navigation, TestRoomSettings.Empty, TestGroupManager.Empty, TestNavigationDatabase.Instance, TestNavigationRewards.Instance));
        Set(room, "_roomUserManager", new RoomUserManager(room, TestRoomUserStore.Instance, new FixedClock(), new TestRewardProgress(), TestChatEmotions.Unused, TestBotAiFactory.Inert, TestGameClientManager.Empty, TestItemRuntime.Travel, TestItemRuntime.Settings));
        Set(room, "_userSnapshots", CatalogSnapshotTestSupport.Proxy<IRoomUserSnapshotService>((_, _) => null));
        room.GetGameMap().GenerateMaps();
        var (client, sent) = HabbiconTestSupport.Client(new Habbo
        {
            Id = 1,
            Username = "johndoe",
            CurrentRoom = room,
            Inventory = new InventoryComponent { Furniture = new FurnitureInventoryComponent([], []) }
        });
        Assert.True(room.GetRoomUserManager().AddAvatarToRoom(client));
        var own = Deploy(room, 21, "Aenueus Squarg", 0, 1, 1);
        var other = Deploy(room, 22, "Fulvus Weggytum", 2, 3, 1);
        sent.Clear();
        var store = new RecordingStore();
        var genetics = new RecordingGenetics();
        var items = CatalogSnapshotTestSupport.Proxy<IItemDataManager>((method, args) =>
            method == nameof(IItemDataManager.GetItemByName) && (string)args[0]! == "mnstr_seed" ? Seed : null);

        var progress = new List<(string Action, int SeedUpdates)>();
        void RecordProgress(string action) => progress.Add((action, sent.Count(p => p.Header == ServerPacketHeader.FurniListAddComposer)));
        var achievements = CatalogSnapshotTestSupport.Proxy<IAchievementManager>((_, args) => { RecordProgress((string)args[1]!); return true; });
        var rewards = CatalogSnapshotTestSupport.Proxy<IRewardTrackManager>((_, args) => { RecordProgress((string)args[1]!); return null; });

        return new(room, client, sent, own, other, store, genetics,
            new MonsterPlantBreedingService(store, genetics, items, achievements, rewards, new FixedClock()), progress);
    }

    private static RoomUser Deploy(Room room, int petId, string name, int rarity, int x, int y)
    {
        var pet = new Pet(petId, 1, room.RoomId, name, MonsterPlant.PetType, "0", "ffffff", 0, 100, 100, 0, Now.AddDays(-3), x, y, 0, 0, 0, 0, -1,
            "2 0 -1 1 1 9 9", "johndoe")
        {
            Plant = new MonsterPlant(petId, rarity, Now.AddDays(-3), Now.AddDays(2), true, false)
        };
        var speeches = new List<RandomSpeech>();
        var user = room.GetRoomUserManager().DeployBot(new(petId, room.RoomId, "pet", "stand", name, "", pet.Look, x, y, 0, 0, 0, 0, 0, 0,
            ref speeches, "", 0, 1, false, 0, false, 0), pet);
        Assert.NotNull(user.BotAi);
        user.BotAi.OnSelfEnterRoom();
        user.UpdateNeeded = false;

        return user;
    }

    private static void Set(object instance, string field, object value) => instance.GetType()
        .GetField(field, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(instance, value);

    private sealed record Fixture(Room Room, GameClient Client, List<(uint Header, byte[] Payload)> Sent, RoomUser Own, RoomUser Other,
        RecordingStore Store, RecordingGenetics Genetics, MonsterPlantBreedingService Service, List<(string Action, int SeedUpdates)> Progress)
    {
        public Task Request(int state, int ownPetId, int otherPetId) => Request(Client, state, ownPetId, otherPetId);

        public Task Request(GameClient client, int state, int ownPetId, int otherPetId) =>
            new BreedPetsEvent(Service).Parse(Room, client, HabbiconTestSupport.Incoming(state, ownPetId, otherPetId));

        public (GameClient Client, List<(uint Header, byte[] Payload)> Received) AddFriend(bool allowsBreeding)
        {
            var (client, received) = HabbiconTestSupport.Client(new Habbo
            {
                Id = 2,
                Username = "friend",
                CurrentRoom = Room,
                Inventory = new InventoryComponent { Furniture = new FurnitureInventoryComponent([], []) }
            });
            Assert.True(Room.GetRoomUserManager().AddAvatarToRoom(client));
            Other.PetData!.OwnerId = 2;
            Other.PetData.Plant!.BreedingPermission = allowsBreeding;
            received.Clear();
            Sent.Clear();

            return (client, received);
        }

        public void Reenter(GameClient client)
        {
            Room.GetRoomUserManager().RemoveUserFromRoom(client, false);
            client.GetHabbo().CurrentRoom = Room;
            Assert.True(Room.GetRoomUserManager().AddAvatarToRoom(client));
        }
    }

    private sealed class RecordingGenetics : IMonsterPlantGenetics
    {
        public List<(int, int)> Bred { get; } = [];

        public MonsterPlantSeedling Roll(ItemDefinition seed, int? rarity) => throw new InvalidOperationException("Breeding plants nothing.");

        public int BreedRarity(int first, int second)
        {
            Bred.Add((first, second));

            return 1;
        }
    }

    private sealed class RecordingStore : IMonsterPlantStore
    {
        public List<(MonsterPlant First, MonsterPlant Second, ItemDefinition Definition, IReadOnlyList<BredSeed> Seeds)> Bred { get; } = [];
        public bool Fail;
        public Action? BeforeBreed;
        public List<MonsterPlant> Treated { get; } = [];

        public Pet? Plant(MonsterPlantSeedRequest request) => throw new InvalidOperationException("Breeding plants nothing.");

        public void Save(MonsterPlant plant) => Treated.Add(plant);

        public bool UseProduct(MonsterPlant plant, uint itemId, uint roomId, int ownerId) => throw new InvalidOperationException("Breeding uses no product.");

        public IReadOnlyList<Item>? Breed(MonsterPlant first, MonsterPlant second, ItemDefinition definition, IReadOnlyList<BredSeed> seeds)
        {
            BeforeBreed?.Invoke();
            Bred.Add((first, second, definition, seeds));

            return Fail
                ? null
                : seeds.Select((seed, index) => new Item
                {
                    Id = 900 + (uint)index,
                    OwnerId = (uint)seed.Owner.Id,
                    Definition = definition,
                    ExtraData = FurniExtraData.Load(definition, "rarity\t" + seed.Rarity, keepLegacy: false)
                }).ToArray();
        }
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
