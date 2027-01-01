using System.Data;
using Dapper;
using Plus.Database;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Items.Rentals;

public sealed record ExpiredFurni(uint ItemId, int OwnerId, uint RoomId);

public enum RentalChange
{
    Done,
    /// <summary>The furni is not rented by this player any more.</summary>
    NotRented,
    /// <summary>The rent would last longer than a rent may last.</summary>
    TooLong
}

[Singleton]
public interface IFurniRentalStore
{
    /// <summary>Starts the time of a placed furni. Null when it runs already or the furni is not rented.</summary>
    FurniRental? Start(uint itemId);

    /// <summary>Starts the time of every placed furni whose time does not run.</summary>
    void StartPlaced();

    IReadOnlyList<ExpiredFurni> Expired(DateTimeOffset before);

    /// <summary>Deletes a furni whose time is over, when it is still where it was.</summary>
    bool DeleteExpired(ExpiredFurni furni);

    FurniRental? Find(uint itemId);

    RentalChange Extend(IDbConnection connection, IDbTransaction transaction, uint itemId, int ownerId, int seconds);

    RentalChange BuyOut(IDbConnection connection, IDbTransaction transaction, uint itemId, int ownerId);

    FurniRental Add(IDbConnection connection, IDbTransaction transaction, uint itemId, int seconds);
}

public sealed class FurniRentalStore(IDatabase database, TimeProvider clock) : IFurniRentalStore
{
    private DateTimeOffset Now()
    {
        var now = clock.GetUtcNow();

        return now.AddTicks(-(now.Ticks % TimeSpan.TicksPerSecond));
    }

    public FurniRental? Start(uint itemId)
    {
        using var connection = database.Connection();
        var started = connection.Execute("""
            UPDATE items_rented SET expires_at = @now + INTERVAL period_seconds SECOND WHERE item_id = @itemId AND expires_at IS NULL
            """, new { itemId, now = Now().UtcDateTime });

        return started == 0 ? null : Find(itemId);
    }

    public void StartPlaced()
    {
        using var connection = database.Connection();
        connection.Execute("""
            UPDATE items_rented rented JOIN items ON items.id = rented.item_id
            SET rented.expires_at = @now + INTERVAL rented.period_seconds SECOND
            WHERE rented.expires_at IS NULL AND items.room_id <> 0
            """, new { now = Now().UtcDateTime });
    }

    public IReadOnlyList<ExpiredFurni> Expired(DateTimeOffset before)
    {
        using var connection = database.Connection();

        return connection.Query<(uint ItemId, int OwnerId, int RoomId)>("""
            SELECT items.id, items.user_id, items.room_id FROM items_rented rented JOIN items ON items.id = rented.item_id
            WHERE rented.expires_at <= @before ORDER BY rented.expires_at LIMIT 200
            """, new { before = before.UtcDateTime }).Select(row => new ExpiredFurni(row.ItemId, row.OwnerId, (uint)row.RoomId)).ToArray();
    }

    public bool DeleteExpired(ExpiredFurni furni)
    {
        using var connection = database.Connection();

        return connection.Execute("""
            DELETE items FROM items JOIN items_rented rented ON rented.item_id = items.id
            WHERE items.id = @ItemId AND items.user_id = @OwnerId AND items.room_id = @RoomId AND rented.expires_at <= @now
            """, new { furni.ItemId, furni.OwnerId, furni.RoomId, now = clock.GetUtcNow().UtcDateTime }) > 0;
    }

    public FurniRental? Find(uint itemId)
    {
        using var connection = database.Connection();

        return connection.QuerySingleOrDefault<RentalRow>("SELECT period_seconds AS PeriodSeconds, TIMESTAMPDIFF(SECOND, '1970-01-01', expires_at) AS ExpiresAt FROM items_rented WHERE item_id = @itemId",
            new { itemId }) is { } row ? new(row.PeriodSeconds, row.End, clock) : null;
    }

    public RentalChange Extend(IDbConnection connection, IDbTransaction transaction, uint itemId, int ownerId, int seconds)
    {
        if (Lock(connection, transaction, itemId, ownerId) is not { } rental) {
            return RentalChange.NotRented;
        }

        if ((long)rental.SecondsLeft + seconds > FurniRental.LongestSeconds || (long)rental.PeriodSeconds + seconds > uint.MaxValue) {
            return RentalChange.TooLong;
        }

        connection.Execute("UPDATE items_rented SET period_seconds = period_seconds + @seconds, expires_at = expires_at + INTERVAL @seconds SECOND WHERE item_id = @itemId",
            new { itemId, seconds }, transaction);

        return RentalChange.Done;
    }

    public RentalChange BuyOut(IDbConnection connection, IDbTransaction transaction, uint itemId, int ownerId)
    {
        if (Lock(connection, transaction, itemId, ownerId) == null) {
            return RentalChange.NotRented;
        }

        connection.Execute("DELETE FROM items_rented WHERE item_id = @itemId", new { itemId }, transaction);

        return RentalChange.Done;
    }

    public FurniRental Add(IDbConnection connection, IDbTransaction transaction, uint itemId, int seconds)
    {
        connection.Execute("INSERT INTO items_rented (item_id, period_seconds) VALUES (@itemId, @seconds)", new { itemId, seconds }, transaction);

        return new(seconds, null, clock);
    }

    private FurniRental? Lock(IDbConnection connection, IDbTransaction transaction, uint itemId, int ownerId)
    {
        var row = connection.QuerySingleOrDefault<RentalRow>("""
            SELECT rented.period_seconds AS PeriodSeconds, TIMESTAMPDIFF(SECOND, '1970-01-01', rented.expires_at) AS ExpiresAt FROM items JOIN items_rented rented ON rented.item_id = items.id
            WHERE items.id = @itemId AND items.user_id = @ownerId FOR UPDATE
            """, new { itemId, ownerId }, transaction);

        return row == null || new FurniRental(row.PeriodSeconds, row.End, clock) is { IsOver: true } ? null : new(row.PeriodSeconds, row.End, clock);
    }

    private sealed class RentalRow
    {
        public int PeriodSeconds { get; set; }
        public long? ExpiresAt { get; set; }

        public DateTimeOffset? End => ExpiresAt is { } end ? DateTimeOffset.FromUnixTimeSeconds(end) : null;
    }
}
