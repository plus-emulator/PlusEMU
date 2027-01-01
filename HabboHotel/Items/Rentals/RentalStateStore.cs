using Dapper;
using Plus.Database;
using Plus.HabboHotel.Rooms.RentableSpaces;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Items.Rentals;

/// <summary>What is rented among the furni of one room or one inventory.</summary>
/// <param name="Rentals">The rented furni.</param>
/// <param name="Rents">The running rent of each rented space.</param>
/// <param name="SpaceOfItem">The rented space that each furni of a renter stands in.</param>
/// <param name="Over">Furni that must not be loaded, because their own time or the time of their space is over.</param>
public sealed record RentalState(IReadOnlyDictionary<uint, FurniRental> Rentals, IReadOnlyDictionary<uint, RentableSpaceRent> Rents,
    IReadOnlyDictionary<uint, uint> SpaceOfItem, IReadOnlySet<uint> Over);

/// <summary>
/// Read before the furni themselves. A furni that is over in this answer stays out of the room, so the clean-up may take it out of the database;
/// a furni that is not over yet is in the room when the clean-up comes.
/// </summary>
[Singleton]
public interface IRentalStateStore
{
    RentalState ForRoom(uint roomId);
    RentalState ForInventory(int userId);
}

public sealed class RentalStateStore(IDatabase database, TimeProvider clock) : IRentalStateStore
{
    public RentalState ForRoom(uint roomId)
    {
        using var connection = database.Connection();
        var now = clock.GetUtcNow();
        var rentals = Rentals(connection.Query<RentedRow>("""
            SELECT rented.item_id AS ItemId, rented.period_seconds AS PeriodSeconds, TIMESTAMPDIFF(SECOND, '1970-01-01', rented.expires_at) AS ExpiresAt
            FROM items JOIN items_rented rented ON rented.item_id = items.id WHERE items.room_id = @roomId
            """, new { roomId }));
        var rents = connection.Query<(uint SpaceId, int RenterId, string Name, long ExpiresAt)>("""
            SELECT rent.space_id, rent.renter_id, users.username, TIMESTAMPDIFF(SECOND, '1970-01-01', rent.expires_at)
            FROM items JOIN rentable_space_rents rent ON rent.space_id = items.id JOIN users ON users.id = rent.renter_id WHERE items.room_id = @roomId
            """, new { roomId }).ToDictionary(row => row.SpaceId, row => new RentableSpaceRent(row.RenterId, row.Name, Utc(row.ExpiresAt)));
        var spaces = rents.Count == 0 ? [] : connection.Query<(uint ItemId, uint SpaceId)>("""
            SELECT placed.item_id, placed.space_id FROM items JOIN rentable_space_items placed ON placed.item_id = items.id
            JOIN rentable_space_rents rent ON rent.space_id = placed.space_id AND rent.renter_id = items.user_id WHERE items.room_id = @roomId
            """, new { roomId }).Where(row => rents.ContainsKey(row.SpaceId)).ToDictionary(row => row.ItemId, row => row.SpaceId);

        return new(rentals, rents, spaces, rentals.Where(pair => pair.Value.IsOver).Select(pair => pair.Key)
            .Concat(spaces.Where(pair => rents[pair.Value].IsOver(now)).Select(pair => pair.Key)).ToHashSet());
    }

    public RentalState ForInventory(int userId)
    {
        using var connection = database.Connection();
        var rentals = Rentals(connection.Query<RentedRow>("""
            SELECT rented.item_id AS ItemId, rented.period_seconds AS PeriodSeconds, TIMESTAMPDIFF(SECOND, '1970-01-01', rented.expires_at) AS ExpiresAt
            FROM items JOIN items_rented rented ON rented.item_id = items.id WHERE items.user_id = @userId AND items.room_id = 0
            """, new { userId }));

        return new(rentals, new Dictionary<uint, RentableSpaceRent>(), new Dictionary<uint, uint>(),
            rentals.Where(pair => pair.Value.IsOver).Select(pair => pair.Key).ToHashSet());
    }

    private Dictionary<uint, FurniRental> Rentals(IEnumerable<RentedRow> rows) =>
        rows.ToDictionary(row => row.ItemId, row => new FurniRental(row.PeriodSeconds, row.ExpiresAt is { } end ? Utc(end) : null, clock));

    private static DateTimeOffset Utc(long seconds) => DateTimeOffset.FromUnixTimeSeconds(seconds);

    private sealed class RentedRow
    {
        public uint ItemId { get; set; }
        public int PeriodSeconds { get; set; }
        public long? ExpiresAt { get; set; }
    }
}
