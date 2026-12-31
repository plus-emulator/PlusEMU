using System.Data;
using Dapper;
using Microsoft.Extensions.Logging;
using Plus.Database;
using Plus.HabboHotel.Catalog.Utilities;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Users;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Rooms.AI.MonsterPlants;

public sealed record MonsterPlantSeedRequest(uint ItemId, uint BaseItem, int OwnerId, string OwnerName, uint RoomId,
    int X, int Y, double Z, string Name, MonsterPlantLook Look, int Rarity, DateTimeOffset PlantedAt);

public sealed record BredSeed(Habbo Owner, int Rarity);

[Singleton]
public interface IMonsterPlantStore
{
    /// <summary>Turns a placed seed into a plant pet: the seed row goes and the pet rows come in one transaction.</summary>
    Pet? Plant(MonsterPlantSeedRequest request);

    void Save(MonsterPlant plant);

    /// <summary>
    /// Saves two bred plants and gives each owner a seed in one transaction. Returns null and changes nothing when either
    /// plant has bred already.
    /// </summary>
    IReadOnlyList<Item>? Breed(MonsterPlant first, MonsterPlant second, ItemDefinition definition, IReadOnlyList<BredSeed> seeds);

    /// <summary>
    /// Saves a plant and deletes the product the owner used on it in one transaction. Returns false and changes nothing
    /// when the owner no longer has the product in that room, or in the inventory for room 0.
    /// </summary>
    bool UseProduct(MonsterPlant plant, uint itemId, uint roomId, int ownerId);
}

public sealed class MonsterPlantStore(IDatabase database, IItemFactory items, ILogger<MonsterPlantStore> logger) : IMonsterPlantStore
{
    public Pet? Plant(MonsterPlantSeedRequest request)
    {
        try {
            using var connection = database.Connection();
            connection.Open();
            using var transaction = connection.BeginTransaction();
            var pet = PetUtility.CreatePet(connection, transaction, request.PlantedAt, request.OwnerName,
                request.OwnerId, request.Name, MonsterPlant.PetType, request.Look.Race.ToString(), request.Look.Color,
                new(request.ItemId, request.BaseItem, request.RoomId, request.X, request.Y, request.Z), request.Look.Parts);

            if (pet == null) {
                return null;
            }

            var plant = MonsterPlant.Seeded(pet.PetId, request.Rarity, request.PlantedAt);
            Insert(connection, transaction, plant);
            transaction.Commit();
            pet.Plant = plant;

            return pet;
        }
        catch (Exception exception) {
            logger.LogError(exception, "Could not plant seed {ItemId} for user {OwnerId} in room {RoomId}",
                request.ItemId, request.OwnerId, request.RoomId);

            return null;
        }
    }

    private const string UpdateSql = """
        UPDATE bots_monsterplants
        SET growth_started_at = @GrowthStartedAt, wellbeing_until = @WellbeingUntil,
            can_breed = @CanBreed, breeding_permission = @BreedingPermission
        WHERE pet_id = @PetId LIMIT 1
        """;

    public void Save(MonsterPlant plant)
    {
        using var connection = database.Connection();
        var updated = connection.Execute(UpdateSql, Row(plant));

        if (updated != 1) {
            throw new InvalidOperationException("The monster plant was not saved.");
        }
    }

    public IReadOnlyList<Item>? Breed(MonsterPlant first, MonsterPlant second, ItemDefinition definition, IReadOnlyList<BredSeed> seeds)
    {
        try {
            using var connection = database.Connection();
            connection.Open();
            using var transaction = connection.BeginTransaction();
            var bred = connection.Execute("UPDATE bots_monsterplants SET can_breed = 0 WHERE pet_id IN @ids AND can_breed = 1",
                new { ids = new[] { first.PetId, second.PetId } }, transaction);

            if (bred != 2) {
                return null;
            }

            var created = seeds.Select(seed => items.CreateSingleItemNullable(connection, transaction, definition, seed.Owner, MonsterPlantSeedRarity.Data(seed.Rarity))).ToArray();
            transaction.Commit();

            return created;
        }
        catch (Exception exception) {
            logger.LogError(exception, "Could not breed plants {First} and {Second}", first.PetId, second.PetId);

            return null;
        }
    }

    public bool UseProduct(MonsterPlant plant, uint itemId, uint roomId, int ownerId)
    {
        try {
            using var connection = database.Connection();
            connection.Open();
            using var transaction = connection.BeginTransaction();

            if (connection.Execute("DELETE FROM items WHERE id = @itemId AND room_id = @roomId AND user_id = @ownerId LIMIT 1",
                    new { itemId, roomId, ownerId }, transaction) != 1
                || connection.Execute(UpdateSql, Row(plant), transaction) != 1) {
                return false;
            }

            transaction.Commit();

            return true;
        }
        catch (Exception exception) {
            logger.LogError(exception, "Could not use item {ItemId} on plant {PetId} for user {OwnerId}", itemId, plant.PetId, ownerId);

            return false;
        }
    }

    internal static void Insert(IDbConnection connection, IDbTransaction? transaction, MonsterPlant plant) => connection.Execute("""
        INSERT INTO bots_monsterplants (pet_id, rarity, growth_started_at, wellbeing_until, can_breed, breeding_permission)
        VALUES (@PetId, @Rarity, @GrowthStartedAt, @WellbeingUntil, @CanBreed, @BreedingPermission)
        """, Row(plant), transaction);

    internal static Dictionary<int, MonsterPlant> LoadForPets(IDbConnection connection, IEnumerable<int> petIds)
    {
        var plants = new Dictionary<int, MonsterPlant>();

        foreach (var ids in petIds.Chunk(500)) {
            var rows = connection.Query<PlantRow>("""
                SELECT pet_id AS PetId, rarity, growth_started_at AS GrowthStartedAt, wellbeing_until AS WellbeingUntil,
                       can_breed AS CanBreed, breeding_permission AS BreedingPermission
                FROM bots_monsterplants WHERE pet_id IN @ids
                """, new { ids });

            foreach (var row in rows) {
                plants[row.PetId] = new MonsterPlant(row.PetId, row.Rarity, Utc(row.GrowthStartedAt), Utc(row.WellbeingUntil),
                    row.CanBreed, row.BreedingPermission);
            }
        }

        return plants;
    }

    private static DateTimeOffset Utc(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));

    private static object Row(MonsterPlant plant) => new
    {
        plant.PetId,
        plant.Rarity,
        GrowthStartedAt = plant.GrowthStartedAt.UtcDateTime,
        WellbeingUntil = plant.WellbeingUntil.UtcDateTime,
        plant.CanBreed,
        plant.BreedingPermission
    };

    private sealed class PlantRow
    {
        public int PetId { get; set; }
        public int Rarity { get; set; }
        public DateTime GrowthStartedAt { get; set; }
        public DateTime WellbeingUntil { get; set; }
        public bool CanBreed { get; set; }
        public bool BreedingPermission { get; set; }
    }
}
