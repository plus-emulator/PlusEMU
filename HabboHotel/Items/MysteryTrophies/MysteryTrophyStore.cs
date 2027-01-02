using Dapper;
using Plus.Database;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Items.MysteryTrophies;

public sealed record MysteryTrophyPrize(string ItemName, int Weight);

/// <summary>A mystery trophy in a room and the trophy that takes its place.</summary>
public sealed record MysteryTrophyOpening(uint ItemId, uint BaseItem, uint OwnerId, uint RoomId, int X, int Y, double Z, int Rotation, uint PrizeBaseItem, string PrizeData);

[Singleton]
public interface IMysteryTrophyStore
{
    IReadOnlyList<MysteryTrophyPrize> Prizes();

    /// <summary>Replaces the mystery trophy with its prize in one transaction. Returns the id of the prize, or null when nothing changed.</summary>
    uint? Open(MysteryTrophyOpening opening);
}

public sealed class MysteryTrophyStore(IDatabase database) : IMysteryTrophyStore
{
    public IReadOnlyList<MysteryTrophyPrize> Prizes()
    {
        using var connection = database.Connection();

        return connection.Query<MysteryTrophyPrize>("SELECT item_name AS ItemName, weight AS Weight FROM mystery_trophy_prizes WHERE weight > 0 ORDER BY item_name").AsList();
    }

    public uint? Open(MysteryTrophyOpening opening)
    {
        using var connection = database.Connection();
        connection.Open();
        using var transaction = connection.BeginTransaction();

        if (connection.Execute("DELETE FROM items WHERE id = @ItemId AND base_item = @BaseItem AND user_id = @OwnerId AND room_id = @RoomId", opening, transaction) != 1) {
            return null;
        }

        connection.Execute("""
            INSERT INTO items (base_item, user_id, room_id, x, y, z, wall_pos, rot, extra_data)
            VALUES (@PrizeBaseItem, @OwnerId, @RoomId, @X, @Y, @Z, '', @Rotation, @PrizeData)
            """, opening, transaction);
        var id = connection.QuerySingle<uint>("SELECT LAST_INSERT_ID()", transaction: transaction);
        transaction.Commit();

        return id;
    }
}
