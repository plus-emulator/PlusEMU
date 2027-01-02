using System.Data;
using Dapper;
using MySqlConnector;
using Plus.Database;
using Plus.HabboHotel.Items;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Rooms.RentableSpaces;

public sealed record RunningRent(uint SpaceId, uint RoomId, int RenterId, DateTimeOffset ExpiresAt);

[Singleton]
public interface IRentableSpaceStore
{
    RentableSpaceTerms? Terms(uint spaceId, uint furnitureId);

    /// <summary>Whether the player rents a space somewhere.</summary>
    bool RentsSpace(int playerId);

    /// <summary>Stores the rent in the transaction that takes the price.</summary>
    RentableSpaceError TryRent(IDbConnection connection, IDbTransaction transaction, uint spaceId, uint roomId, int renterId, DateTimeOffset expiresAt);

    /// <summary>Notes that the furni stands in the rented space. False when the rent does not run.</summary>
    bool Track(uint itemId, uint spaceId, int renterId);

    void Forget(uint itemId);

    IReadOnlyList<RunningRent> Expired(DateTimeOffset before);

    RunningRent? Find(uint spaceId);

    /// <summary>Ends this rent and puts the furni of the renter back into the inventory, all or nothing. Null when this rent does not exist any more.</summary>
    IReadOnlySet<uint>? End(RunningRent rent);

    /// <summary>Ends the rents of a room that is deleted. The room returns all furni itself.</summary>
    void EndInRoom(IDbConnection connection, IDbTransaction transaction, uint roomId);
}

public sealed class RentableSpaceStore(IDatabase database, TimeProvider clock) : IRentableSpaceStore
{
    public RentableSpaceTerms? Terms(uint spaceId, uint furnitureId)
    {
        using var connection = database.Connection();

        return connection.QueryFirstOrDefault<TermsRow>("""
            SELECT cost, points_type AS PointsType, period_seconds AS PeriodSeconds, club_level AS ClubLevel, enabled FROM rentable_space_terms
            WHERE furniture_id = @furnitureId AND item_id IN (0, @spaceId) ORDER BY item_id DESC LIMIT 1
            """, new { spaceId, furnitureId }) is { } row ? new(row.Cost, row.PointsType, row.PeriodSeconds, row.ClubLevel, row.Enabled) : null;
    }

    public bool RentsSpace(int playerId)
    {
        using var connection = database.Connection();

        return connection.ExecuteScalar<int>("SELECT COUNT(*) FROM rentable_space_rents WHERE renter_id = @playerId", new { playerId }) > 0;
    }

    public RentableSpaceError TryRent(IDbConnection connection, IDbTransaction transaction, uint spaceId, uint roomId, int renterId, DateTimeOffset expiresAt)
    {
        if (connection.ExecuteScalar<int?>("SELECT room_id FROM items WHERE id = @spaceId FOR UPDATE", new { spaceId }, transaction) != roomId) {
            return RentableSpaceError.Failed;
        }

        if (connection.ExecuteScalar<int>("SELECT COUNT(*) FROM rentable_space_rents WHERE space_id = @spaceId", new { spaceId }, transaction) > 0) {
            return RentableSpaceError.AlreadyRented;
        }

        try {
            connection.Execute("INSERT INTO rentable_space_rents (space_id, renter_id, expires_at) VALUES (@spaceId, @renterId, @expiresAt)",
                new { spaceId, renterId, expiresAt = expiresAt.UtcDateTime }, transaction);
        }
        catch (MySqlException exception) when (exception.ErrorCode == MySqlErrorCode.DuplicateKeyEntry) {
            return RentableSpaceError.OneSpaceEach;
        }

        return RentableSpaceError.None;
    }

    public bool Track(uint itemId, uint spaceId, int renterId)
    {
        using var connection = database.Connection();

        return connection.Execute("""
            REPLACE INTO rentable_space_items (item_id, space_id)
            SELECT @itemId, space_id FROM rentable_space_rents WHERE space_id = @spaceId AND renter_id = @renterId AND expires_at > @now
            """, new { itemId, spaceId, renterId, now = clock.GetUtcNow().UtcDateTime }) > 0;
    }

    public void Forget(uint itemId)
    {
        using var connection = database.Connection();
        connection.Execute("DELETE FROM rentable_space_items WHERE item_id = @itemId", new { itemId });
    }

    public IReadOnlyList<RunningRent> Expired(DateTimeOffset before)
    {
        using var connection = database.Connection();

        return connection.Query<RentRow>(RentColumns + " WHERE rent.expires_at <= @before ORDER BY rent.expires_at LIMIT 200",
            new { before = before.UtcDateTime }).Select(row => row.ToRent()).ToArray();
    }

    public RunningRent? Find(uint spaceId)
    {
        using var connection = database.Connection();

        return connection.QuerySingleOrDefault<RentRow>(RentColumns + " WHERE rent.space_id = @spaceId", new { spaceId })?.ToRent();
    }

    public IReadOnlySet<uint>? End(RunningRent rent)
    {
        using var connection = database.Connection();
        connection.Open();
        using var transaction = connection.BeginTransaction();
        var keys = new { rent.SpaceId, rent.RenterId, expiresAt = rent.ExpiresAt.UtcDateTime };

        if (connection.ExecuteScalar<uint?>("SELECT space_id FROM rentable_space_rents WHERE space_id = @SpaceId AND renter_id = @RenterId AND expires_at = @expiresAt FOR UPDATE",
                keys, transaction) == null) {
            return null;
        }

        var items = connection.Query<uint>("""
            SELECT items.id FROM rentable_space_items placed JOIN items ON items.id = placed.item_id JOIN items space ON space.id = placed.space_id
            WHERE placed.space_id = @SpaceId AND items.user_id = @RenterId AND items.room_id = space.room_id AND items.room_id <> 0 FOR UPDATE
            """, keys, transaction).ToHashSet();

        if (items.Count > 0) {
            connection.Execute("UPDATE items SET room_id = 0 WHERE id IN @items", new { items }, transaction);
        }

        connection.Execute("DELETE FROM rentable_space_rents WHERE space_id = @SpaceId", keys, transaction);
        transaction.Commit();

        return items;
    }

    public void EndInRoom(IDbConnection connection, IDbTransaction transaction, uint roomId) =>
        connection.Execute("DELETE rent FROM rentable_space_rents rent JOIN items ON items.id = rent.space_id WHERE items.room_id = @roomId", new { roomId }, transaction);

    private const string RentColumns = """
        SELECT rent.space_id AS SpaceId, items.room_id AS RoomId, rent.renter_id AS RenterId, TIMESTAMPDIFF(SECOND, '1970-01-01', rent.expires_at) AS ExpiresAt
        FROM rentable_space_rents rent JOIN items ON items.id = rent.space_id
        """;

    private sealed class RentRow
    {
        public uint SpaceId { get; set; }
        public int RoomId { get; set; }
        public int RenterId { get; set; }
        public long ExpiresAt { get; set; }

        public RunningRent ToRent() => new(SpaceId, (uint)RoomId, RenterId, DateTimeOffset.FromUnixTimeSeconds(ExpiresAt));
    }

    private sealed class TermsRow
    {
        public int Cost { get; set; }
        public int? PointsType { get; set; }
        public int PeriodSeconds { get; set; }
        public int ClubLevel { get; set; }
        public bool Enabled { get; set; }
    }
}
