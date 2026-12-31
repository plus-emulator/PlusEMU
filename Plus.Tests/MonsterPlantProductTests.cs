using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Reflection;
using Plus.Communication.Packets.Incoming.Rooms.AI.Pets.Horse;
using Plus.Communication.Packets.Outgoing;
using Plus.Communication.Packets.Outgoing.Rooms.AI.Pets;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.DataFormat;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.AI;
using Plus.HabboHotel.Rooms.AI.MonsterPlants;
using Plus.HabboHotel.Rooms.AI.Speech;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.Inventory;
using Plus.HabboHotel.Users.Inventory.Furniture;
using Xunit;

namespace Plus.Tests;

public sealed class MonsterPlantProductTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2040-01-01T00:00:00Z");

    [Fact]
    public void ARevivalPotionBringsADeadPlantBackWithFullWellbeing()
    {
        var dead = new MonsterPlant(1, 4, Now.AddDays(-10), Now.AddDays(-1), false, true);

        var revived = Assert.IsType<MonsterPlant>(dead.AfterRevival(Now));

        Assert.False(revived.IsDead(Now));
        Assert.Equal(Now + MonsterPlant.GrownMaxWellbeing, revived.WellbeingUntil);
        Assert.Equal(120, revived.Energy(Now));
        Assert.Equal((1, 4, Now.AddDays(-10), false, true),
            (revived.PetId, revived.Rarity, revived.GrowthStartedAt, revived.CanBreed, revived.BreedingPermission));
    }

    [Fact]
    public void ARevivedSeedlingGetsASeedlingsWellbeing()
    {
        var dead = MonsterPlant.Seeded(1, 0, Now.AddDays(-1.75));

        var revived = Assert.IsType<MonsterPlant>(dead.AfterRevival(Now));

        Assert.Equal(Now + MonsterPlant.SeedlingMaxWellbeing, revived.WellbeingUntil);
    }

    [Fact]
    public void ALivingPlantCannotBeRevived()
    {
        Assert.Null(new MonsterPlant(1, 0, Now.AddDays(-3), Now.AddSeconds(1), true, false).AfterRevival(Now));
    }

    [Fact]
    public void ARebreedingPotionLetsAGrownPlantThatBredBreedAgain()
    {
        var bred = new MonsterPlant(1, 3, Now.AddDays(-3), Now.AddDays(1), false, true);

        var rebred = Assert.IsType<MonsterPlant>(bred.AfterRebreeding(Now));

        Assert.True(rebred.CanBreedNow(Now));
        Assert.Equal((1, 3, Now.AddDays(-3), Now.AddDays(1), true),
            (rebred.PetId, rebred.Rarity, rebred.GrowthStartedAt, rebred.WellbeingUntil, rebred.BreedingPermission));
    }

    [Theory]
    [InlineData("growing")]
    [InlineData("can still breed")]
    [InlineData("dead")]
    public void OnlyAGrownLivingPlantThatBredCanBeRebred(string scenario)
    {
        var plant = scenario switch
        {
            "growing" => new MonsterPlant(1, 0, Now.AddHours(-1), Now.AddDays(1), false, false),
            "can still breed" => new MonsterPlant(1, 0, Now.AddDays(-3), Now.AddDays(1), true, false),
            _ => new MonsterPlant(1, 0, Now.AddDays(-5), Now.AddSeconds(-1), false, false)
        };

        Assert.Null(plant.AfterRebreeding(Now));
    }

    [Fact]
    public void AFertiliserMakesAGrowingPlantFullyGrownAtOnce()
    {
        var growing = new MonsterPlant(1, 2, Now.AddHours(-9), Now.AddHours(20), true, false);

        var grown = Assert.IsType<MonsterPlant>(growing.AfterFertilizing(Now));

        Assert.True(grown.IsGrown(Now));
        Assert.Equal((7, "std", TimeSpan.Zero), (grown.Level(Now), grown.Posture(Now), grown.RemainingGrowth(Now)));
        Assert.True(grown.CanBreedNow(Now));
        Assert.Equal((1, 2, Now.AddHours(20), false), (grown.PetId, grown.Rarity, grown.WellbeingUntil, grown.BreedingPermission));
    }

    [Theory]
    [InlineData("grown")]
    [InlineData("dead")]
    public void OnlyAGrowingLivingPlantCanBeFertilized(string scenario)
    {
        var plant = scenario == "grown"
            ? new MonsterPlant(1, 0, Now.AddDays(-2), Now.AddDays(1), true, false)
            : new MonsterPlant(1, 0, Now.AddHours(-40), Now.AddSeconds(-1), true, false);

        Assert.Null(plant.AfterFertilizing(Now));
    }

    [Fact]
    public async Task ARevivalPotionFromTheInventoryRevivesTheOwnersDeadPlant()
    {
        var world = World(DeadPlant);
        world.Stock(Revival);

        await world.Use(40, 21);

        var used = Assert.Single(world.Store.Used);
        Assert.Equal((21, 40u, 0u, 1), (used.Plant.PetId, used.ItemId, used.RoomId, used.OwnerId));
        var plant = world.Plant.PetData!.Plant!;
        Assert.Same(used.Plant, plant);
        Assert.False(plant.IsDead(Now));
        Assert.Equal(Now + MonsterPlant.GrownMaxWellbeing, plant.WellbeingUntil);
        Assert.NotNull(world.Client.GetHabbo().Inventory);
        Assert.Null(world.Client.GetHabbo().Inventory.Furniture.GetItem(40));
        Assert.Equal(40, Int(world.Sent.Single(p => p.Header == ServerPacketHeader.FurniListRemoveComposer).Payload, 0));
        var status = world.Sent.Single(p => p.Header == ServerPacketHeader.PetStatusUpdateComposer).Payload;
        Assert.Equal((world.Plant.VirtualId, 21, false), (Int(status, 0), Int(status, 4), status[10] == 1));
        Assert.Equal(["std"], world.Plant.Statusses.Keys);
        Assert.Equal((21, 1, (int)PetSupplement.Revive), Supplement(world));
        Assert.Empty(world.Horses.Applied);
    }

    [Fact]
    public async Task ARebreedingPotionInTheRoomLetsTheOwnersPlantBreedAgain()
    {
        var world = World(BredPlant(3));
        world.Place(Rebreed("mnstr_rebreed"));

        await world.Use(50, 21);

        var used = Assert.Single(world.Store.Used);
        Assert.Equal((21, 50u, 42u, 1), (used.Plant.PetId, used.ItemId, used.RoomId, used.OwnerId));
        Assert.True(world.Plant.PetData!.Plant!.CanBreedNow(Now));
        Assert.Null(world.Room.GetRoomItemHandler().GetItem(50));
        Assert.Contains(world.Sent, p => p.Header == ServerPacketHeader.ObjectRemoveComposer);
        var status = world.Sent.Single(p => p.Header == ServerPacketHeader.PetStatusUpdateComposer).Payload;
        Assert.Equal((21, true, false), (Int(status, 4), status[8] == 1, status[10] == 1));
        Assert.Equal((21, 1, (int)PetSupplement.RebreedFertilizer), Supplement(world));
    }

    [Fact]
    public async Task AFertiliserInTheRoomGrowsTheOwnersPlantAtOnce()
    {
        var world = World(GrowingPlant);
        world.Place(Fertiliser);

        await world.Use(50, 21);

        var used = Assert.Single(world.Store.Used);
        Assert.Equal((21, 50u, 42u, 1), (used.Plant.PetId, used.ItemId, used.RoomId, used.OwnerId));
        var plant = world.Plant.PetData!.Plant!;
        Assert.Equal((7, "std"), (plant.Level(Now), plant.Posture(Now)));
        Assert.True(world.Plant.Statusses.ContainsKey("std"));
        Assert.Null(world.Room.GetRoomItemHandler().GetItem(50));
        var level = world.Sent.Single(p => p.Header == ServerPacketHeader.PetLevelUpdateComposer).Payload;
        Assert.Equal((21, 7), (Int(level, 4), Int(level, 8)));
        Assert.Equal((21, 1, (int)PetSupplement.SpeedFertilizer), Supplement(world));
    }

    [Theory]
    [InlineData("mnstr_rebreed", 0, true)]
    [InlineData("mnstr_rebreed", 5, true)]
    [InlineData("mnstr_rebreed", 6, false)]
    [InlineData("mnstr_rebreed_2", 5, false)]
    [InlineData("mnstr_rebreed_2", 6, true)]
    [InlineData("mnstr_rebreed_2", 8, true)]
    [InlineData("mnstr_rebreed_2", 9, false)]
    [InlineData("mnstr_rebreed_3", 8, false)]
    [InlineData("mnstr_rebreed_3", 9, true)]
    [InlineData("mnstr_rebreed_3", 11, true)]
    public async Task ARebreedingPotionOnlyWorksOnPlantsOfItsRarity(string potion, int rarity, bool works)
    {
        var world = World(BredPlant(rarity));
        world.Place(Rebreed(potion));

        await world.Use(50, 21);

        Assert.Equal(works, world.Plant.PetData!.Plant!.CanBreed);
        Assert.Equal(works, world.Room.GetRoomItemHandler().GetItem(50) == null);
        Assert.Equal(works ? 1 : 0, world.Store.Used.Count);
    }

    [Theory]
    [InlineData("revive a living plant")]
    [InlineData("rebreed a plant that can breed")]
    [InlineData("fertilize a grown plant")]
    [InlineData("fertilize a dead plant")]
    [InlineData("another owner's plant")]
    [InlineData("another owner's product")]
    [InlineData("unknown product")]
    [InlineData("not a plant product")]
    [InlineData("user not in the room")]
    [InlineData("failed save")]
    public async Task AnInvalidUseChangesNothing(string scenario)
    {
        var (start, product) = scenario switch
        {
            "revive a living plant" => (GrowingPlant, Revival),
            "rebreed a plant that can breed" => (GrowingPlant with { GrowthStartedAt = Now.AddDays(-3) }, Rebreed("mnstr_rebreed")),
            "fertilize a grown plant" => (BredPlant(0), Fertiliser),
            "fertilize a dead plant" => (DeadPlant with { GrowthStartedAt = Now.AddHours(-40) }, Fertiliser),
            "not a plant product" => (DeadPlant, new ItemDefinition { Id = 4973, Type = ItemType.Floor, ItemName = "horse_hairdye_13", InteractionType = InteractionType.HorseHairDye, CustomParams = "15 2,3 81,81" }),
            _ => (DeadPlant, Revival)
        };
        var world = World(start);
        var item = world.Place(product);

        switch (scenario) {
            case "another owner's plant":
                world.Plant.PetData!.OwnerId = 2;
                break;
            case "another owner's product":
                item.OwnerId = 2;
                item.UserId = 2;
                break;
            case "user not in the room":
                world.Client.GetHabbo().CurrentRoom = null;
                break;
            case "failed save":
                world.Store.Fail = true;
                break;
        }

        var before = world.Plant.PetData!.Plant;
        await world.Use(scenario == "unknown product" ? 51 : 50, 21);

        Assert.Same(before, world.Plant.PetData.Plant);
        Assert.Same(item, world.Room.GetRoomItemHandler().GetItem(50));
        Assert.DoesNotContain(world.Sent, p => p.Header is ServerPacketHeader.PetSupplementedNotificationComposer or ServerPacketHeader.ObjectRemoveComposer
            or ServerPacketHeader.FurniListRemoveComposer or ServerPacketHeader.PetStatusUpdateComposer);
        Assert.Empty(world.Horses.Applied);
    }

    [Fact]
    public async Task AProductForAnotherPetGoesToTheHorseProducts()
    {
        var world = World(DeadPlant);

        await world.Use(40, 99);

        Assert.Equal([(40u, 99)], world.Horses.Applied);
        Assert.Empty(world.Store.Used);
    }

    [Fact]
    public void TheSupplementNotificationHasHabbosLayout()
    {
        var packet = new HabbiconTestSupport.RecordingPacket();

        new PetSupplementedNotificationComposer(21, 1, PetSupplement.Revive).Compose(packet);

        Assert.Equal(new object[] { 21, 1, 2 }, packet.Writes);
    }

    private static readonly MonsterPlantStart DeadPlant = new(0, Now.AddDays(-5), Now.AddDays(-1), false);
    private static readonly MonsterPlantStart GrowingPlant = new(0, Now.AddHours(-9), Now.AddHours(20), true);
    private static MonsterPlantStart BredPlant(int rarity) => new(rarity, Now.AddDays(-3), Now.AddDays(1), false);

    private static readonly ItemDefinition Revival = Product(4578, "mnstr_revival", FurniCategory.MonsterplantRevival);
    private static readonly ItemDefinition Fertiliser = Product(4593, "mnstr_fert", FurniCategory.MonsterplantFertilize);
    private static ItemDefinition Rebreed(string name) => Product(4592, name, FurniCategory.MonsterplantRebreed);

    private static ItemDefinition Product(uint id, string name, FurniCategory category) => new()
    {
        Id = id,
        SpriteId = (int)id,
        Type = ItemType.Floor,
        ItemName = name,
        SpecialType = (int)category,
        CustomParams = "16"
    };

    private static (int PetId, int UserId, int Type) Supplement(Fixture world)
    {
        var payload = world.Sent.Single(p => p.Header == ServerPacketHeader.PetSupplementedNotificationComposer).Payload;

        return (Int(payload, 0), Int(payload, 4), Int(payload, 8));
    }

    private static int Int(byte[] payload, int offset) => BinaryPrimitives.ReadInt32BigEndian(payload.AsSpan(offset, 4));

    private static Fixture World(MonsterPlantStart start)
    {
        var model = new RoomModel("product-test", 0, 0, 0, 0, "00000\r00000\r00000", 0, 0, false);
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
        var plant = Deploy(room, start);
        sent.Clear();
        var store = new RecordingStore();
        var horses = new RecordingHorses();

        return new(room, client, sent, plant, store, horses, new MonsterPlantProductService(store, new FixedClock()));
    }

    private static RoomUser Deploy(Room room, MonsterPlantStart start)
    {
        var pet = new Pet(21, 1, room.RoomId, "Aenueus Squarg", MonsterPlant.PetType, "0", "ffffff", 0, 100, 100, 0, start.GrowthStartedAt, 1, 1, 0, 0, 0, 0, -1,
            "2 0 -1 1 1 9 9", "johndoe")
        {
            Plant = new MonsterPlant(21, start.Rarity, start.GrowthStartedAt, start.WellbeingUntil, start.CanBreed, false)
        };
        var speeches = new List<RandomSpeech>();
        var user = room.GetRoomUserManager().DeployBot(new(21, room.RoomId, "pet", "stand", pet.Name, "", pet.Look, 1, 1, 0, 0, 0, 0, 0, 0,
            ref speeches, "", 0, 1, false, 0, false, 0), pet);
        Assert.NotNull(user.BotAi);
        user.BotAi.OnSelfEnterRoom();
        user.UpdateNeeded = false;

        return user;
    }

    private static void Set(object instance, string field, object value) => instance.GetType()
        .GetField(field, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(instance, value);

    private sealed record MonsterPlantStart(int Rarity, DateTimeOffset GrowthStartedAt, DateTimeOffset WellbeingUntil, bool CanBreed);

    private sealed record Fixture(Room Room, GameClient Client, List<(uint Header, byte[] Payload)> Sent, RoomUser Plant,
        RecordingStore Store, RecordingHorses Horses, MonsterPlantProductService Service)
    {
        public Task Use(int itemId, int petId) =>
            new ApplyHorseEffectEvent(Horses, Service).Parse(Room, Client, HabbiconTestSupport.Incoming(itemId, petId));

        public void Stock(ItemDefinition definition)
        {
            Assert.NotNull(Client.GetHabbo().Inventory);
            Assert.True(Client.GetHabbo().Inventory.Furniture.AddItem(new InventoryItem { Id = 40, OwnerId = 1, Definition = definition }));

        }

        public Item Place(ItemDefinition definition)
        {
            var item = new Item
            {
                Id = 50,
                OwnerId = 1,
                UserId = 1,
                RoomId = 42,
                Definition = definition,
                ExtraData = new LegacyDataFormat { Data = "" }
            };
            item.SetState(3, 1, 0);
            item.Attach(Room, TestItemRuntime.Interactors, TestItemRuntime.Travel, TestItemRuntime.Rewards);
            var floor = (ConcurrentDictionary<uint, Item>)typeof(RoomItemHandling).GetField("_floorItems", BindingFlags.NonPublic | BindingFlags.Instance)!
                .GetValue(Room.GetRoomItemHandler())!;
            floor.AddOrUpdate(item.Id, item, (_, _) => item);
            Room.GetGameMap().GenerateMaps();
            Sent.Clear();

            return item;
        }
    }

    private sealed class RecordingStore : IMonsterPlantStore
    {
        public List<(MonsterPlant Plant, uint ItemId, uint RoomId, int OwnerId)> Used { get; } = [];
        public bool Fail;

        public Pet? Plant(MonsterPlantSeedRequest request) => throw new InvalidOperationException("A product plants nothing.");

        public void Save(MonsterPlant plant) => throw new InvalidOperationException("A product saves with its item.");

        public IReadOnlyList<Item>? Breed(MonsterPlant first, MonsterPlant second, ItemDefinition definition, IReadOnlyList<BredSeed> seeds) =>
            throw new InvalidOperationException("A product breeds nothing.");

        public bool UseProduct(MonsterPlant plant, uint itemId, uint roomId, int ownerId)
        {
            if (Fail) {
                return false;
            }

            Used.Add((plant, itemId, roomId, ownerId));

            return true;
        }
    }

    private sealed class RecordingHorses : IHorseCustomizationService
    {
        public List<(uint ItemId, int PetId)> Applied { get; } = [];
        public void RemoveSaddle(GameClient session, int petId) => throw new NotSupportedException();
        public void ToggleRiding(Room room, GameClient session, int petId) => throw new NotSupportedException();
        public void ApplyEffect(Room room, GameClient session, uint itemId, int petId) => Applied.Add((itemId, petId));
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
