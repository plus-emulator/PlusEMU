using System.Data;
using Dapper;
using Plus.Database;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Users;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Rooms.AI.MonsterPlants;

/// <summary>A dead plant in a room and the compost furni that takes its place.</summary>
public sealed record MonsterPlantCompost(int PetId, int OwnerId, uint RoomId, uint BaseItem, int X, int Y, double Z);

[Singleton]
public interface IMonsterPlantHarvestStore
{
    /// <summary>Replaces the plant with the compost in one transaction. Returns the id of the compost, or null when nothing changed.</summary>
    uint? Compost(MonsterPlantCompost compost);

    /// <summary>Replaces the plant with a seed of its rarity in one transaction. Returns null when nothing changed.</summary>
    Item? Harvest(MonsterPlant plant, Habbo owner, uint roomId, ItemDefinition seed);
}

public sealed class MonsterPlantHarvestStore(IDatabase database, IItemFactory items) : IMonsterPlantHarvestStore
{
    public uint? Compost(MonsterPlantCompost compost)
    {
        using var connection = database.Connection();
        connection.Open();
        using var transaction = connection.BeginTransaction();

        if (!Remove(connection, transaction, compost.PetId, compost.OwnerId, compost.RoomId)) {
            return null;
        }

        connection.Execute("""
            INSERT INTO items (base_item, user_id, room_id, x, y, z, wall_pos, rot, extra_data)
            VALUES (@BaseItem, @OwnerId, @RoomId, @X, @Y, @Z, '', 0, '')
            """, compost, transaction);
        var id = connection.QuerySingle<uint>("SELECT LAST_INSERT_ID()", transaction: transaction);
        transaction.Commit();

        return id;
    }

    public Item? Harvest(MonsterPlant plant, Habbo owner, uint roomId, ItemDefinition seed)
    {
        using var connection = database.Connection();
        connection.Open();
        using var transaction = connection.BeginTransaction();

        if (!Remove(connection, transaction, plant.PetId, owner.Id, roomId)) {
            return null;
        }

        var item = items.CreateSingleItemNullable(connection, transaction, seed, owner, MonsterPlantSeedRarity.Data(plant.Rarity));
        transaction.Commit();

        return item;
    }

    private static bool Remove(IDbConnection connection, IDbTransaction transaction, int petId, int ownerId, uint roomId) =>
        connection.Execute("DELETE FROM bots_monsterplants WHERE pet_id = @petId", new { petId }, transaction) == 1
        && connection.Execute("DELETE FROM bots WHERE id = @petId AND user_id = @ownerId AND room_id = @roomId AND ai_type = 'pet'",
            new { petId, ownerId, roomId }, transaction) == 1;
}
