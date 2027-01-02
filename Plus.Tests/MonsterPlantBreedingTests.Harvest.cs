using Dapper;
using Plus.Communication.Packets.Incoming.Rooms.AI.Pets;
using Plus.Communication.Packets.Outgoing;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Rooms.AI.MonsterPlants;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.Inventory.Furniture;
using Xunit;

namespace Plus.Tests;

public sealed partial class MonsterPlantBreedingTests
{
    private static readonly ItemDefinition CompostFurni = new() { Id = 4830, Type = ItemType.Floor, ItemName = "mnstr_compost", PublicName = "", Width = 1, Length = 1 };

    [Fact]
    public async Task APlayerHarvestsASeedFromHisGrownPlant()
    {
        var world = World();
        var (service, store) = Harvesting();
        await new HarvestPlantEvent(service).Parse(world.Room, world.Client, HabbiconTestSupport.Incoming(21));
        await new HarvestPlantEvent(service).Parse(world.Room, world.Client, HabbiconTestSupport.Incoming(21));
        Assert.Equal([21], store.Harvested);
        Assert.False(world.Room.GetRoomUserManager().TryGetPet(21, out _));
        Assert.Equal(900u, Assert.Single(world.Client.GetHabbo().Inventory!.Furniture.GetItems).Id);
        Assert.Contains(world.Sent, packet => packet.Header == ServerPacketHeader.UserRemoveComposer);
        Assert.Contains(world.Sent, packet => packet.Header == ServerPacketHeader.FurniListAddComposer);
    }

    [Theory]
    [InlineData("other owner")]
    [InlineData("growing")]
    [InlineData("bred before")]
    [InlineData("dead")]
    [InlineData("switched off")]
    public void OnlyAnOwnGrownPlantThatCanBreedIsHarvested(string scenario)
    {
        var world = World();
        var (service, store) = Harvesting(scenario == "switched off" ? "monsterplants.harvest.enabled" : "");
        var pet = world.Own.PetData!;
        pet.OwnerId = scenario == "other owner" ? 2 : 1;
        pet.Plant = scenario switch
        {
            "growing" => new(21, 2, Now.AddHours(-1), Now.AddDays(1), true, false),
            "bred before" => new(21, 2, Now.AddDays(-3), Now.AddDays(1), false, false),
            "dead" => new(21, 2, Now.AddDays(-5), Now.AddSeconds(-1), true, false),
            _ => pet.Plant
        };
        service.Harvest(world.Room, world.Client, 21);
        Assert.Empty(store.Harvested);
        Assert.True(world.Room.GetRoomUserManager().TryGetPet(21, out _));
    }

    [Fact]
    public async Task TheRoomOwnerTurnsADeadPlantIntoCompostOfThePlantOwner()
    {
        var world = World();
        var (friend, _) = world.AddFriend(allowsBreeding: false);
        var (service, store) = Harvesting();
        world.Room.OwnerId = 1;
        world.Room.Type = "private";
        await new CompostPlantEvent(service).Parse(world.Room, world.Client, HabbiconTestSupport.Incoming(22));
        Assert.Empty(store.Composted);

        world.Other.PetData!.Plant = new(22, 2, Now.AddDays(-5), Now.AddSeconds(-1), true, false);
        service.Compost(world.Room, friend, 22);
        Assert.Empty(store.Composted);

        service.Compost(world.Room, world.Client, 22);
        service.Compost(world.Room, world.Client, 22);
        Assert.Equal([new(22, 2, 42, 4830, 3, 1, 0)], store.Composted);
        Assert.False(world.Room.GetRoomUserManager().TryGetPet(22, out _));
        var compost = world.Room.GetRoomItemHandler().GetItem(950)!;
        Assert.Equal((2u, 3, 1), (compost.OwnerId, compost.GetX, compost.GetY));
    }

    [FoundationRuntimeDatabaseFact]
    public Task APlantGivesItsSeedOrCompostOnce() => FoundationRuntimeDatabase.Run((database, connection) =>
    {
        connection.Execute("""
            INSERT INTO users (id, username) VALUES (1, 'Alice');
            INSERT INTO rooms (id, caption, owner, model_name) VALUES (42, 'Room', 1, 'model_a');
            INSERT INTO bots (id, room_id, user_id, ai_type, name, motto, look) VALUES (21, 42, 1, 'pet', 'a', '', ''), (22, 42, 1, 'pet', 'b', '', '');
            INSERT INTO bots_petdata (id, type) VALUES (21, 16), (22, 16);
            INSERT INTO bots_monsterplants (pet_id, rarity, growth_started_at, wellbeing_until) VALUES (21, 4, '2039-12-01', '2040-01-02'), (22, 4, '2039-12-01', '2039-12-02')
            """);
        var store = new MonsterPlantHarvestStore(database, new ItemFactory());
        var habbo = new Habbo { Id = 1, Username = "Alice" };
        var plant = new MonsterPlant(21, 4, Now.AddDays(-3), Now.AddDays(1), true, false);
        var seed = new ItemDefinition { Id = 31144, Type = ItemType.Floor, ItemName = "mnstr_seed" };
        Assert.Null(store.Harvest(plant, habbo, 43, seed));
        var item = store.Harvest(plant, habbo, 42, seed)!;
        Assert.Null(store.Harvest(plant, habbo, 42, seed));
        Assert.Equal((31144u, 1, 0, MonsterPlantSeedRarity.Data(4)),
            connection.QuerySingle<(uint, int, int, string)>("SELECT base_item, user_id, room_id, extra_data FROM items WHERE id = @Id", new { item.Id }));

        var compost = new MonsterPlantCompost(22, 1, 42, 4830, 3, 1, 0.5);
        var compostId = store.Compost(compost);
        Assert.Null(store.Compost(compost));
        Assert.Equal((4830u, 42, 3, 1, 0.5), connection.QuerySingle<(uint, int, int, int, double)>("SELECT base_item, room_id, x, y, z FROM items WHERE id = @compostId", new { compostId }));
        Assert.Equal(0, connection.ExecuteScalar<int>("SELECT (SELECT COUNT(*) FROM bots) + (SELECT COUNT(*) FROM bots_petdata) + (SELECT COUNT(*) FROM bots_monsterplants)"));

        return Task.CompletedTask;
    });

    private static (MonsterPlantHarvestService Service, RecordingHarvest Store) Harvesting(string switchedOff = "")
    {
        var store = new RecordingHarvest();
        var definitions = CatalogSnapshotTestSupport.Proxy<IItemDataManager>((_, args) => (string)args[0]! switch { "mnstr_seed" => Seed, "mnstr_compost" => CompostFurni, _ => null });

        return (new(store, definitions, new TestRoomSettings(new() { [switchedOff] = "0" }), new FixedClock()), store);
    }

    private sealed class RecordingHarvest : IMonsterPlantHarvestStore
    {
        public List<MonsterPlantCompost> Composted { get; } = [];
        public List<int> Harvested { get; } = [];

        public uint? Compost(MonsterPlantCompost compost)
        {
            Composted.Add(compost);

            return 950;
        }

        public Item? Harvest(MonsterPlant plant, Habbo owner, uint roomId, ItemDefinition seed)
        {
            Harvested.Add(plant.PetId);

            return new() { Id = 900, OwnerId = (uint)owner.Id, Definition = seed, ExtraData = FurniExtraData.Load(seed, MonsterPlantSeedRarity.Data(plant.Rarity), keepLegacy: false) };
        }
    }
}
