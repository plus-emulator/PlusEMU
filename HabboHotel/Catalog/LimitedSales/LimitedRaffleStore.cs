using System.Data;
using Dapper;
using Plus.Database;
using Plus.HabboHotel.Badges;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Subscriptions;
using Plus.HabboHotel.Users;

namespace Plus.HabboHotel.Catalog.LimitedSales;

public enum RaffleState
{
    Entered,
    Won,
    Lost,
    Cancelled
}

/// <summary>What one player paid to take part, and after the draw the serial that the player won.</summary>
public sealed record RaffleEntry(int OfferId, int UserId, uint FurnitureId, string ExtraData, int Credits, int Points, int PointsType, DateTimeOffset EnteredAt,
    RaffleState State = RaffleState.Entered, uint Serial = 0, uint Series = 0);

public sealed record RafflePrize(Item Item, IReadOnlyCollection<string> BadgeCodes);

public enum RaffleEntryResult
{
    Entered,
    AlreadyEntered,
    SoldOut,
    Closed,
    NotPaid
}

public interface ILimitedRaffleStore
{
    /// <summary>Writes the entry inside the payment of the player.</summary>
    RaffleEntryResult Enter(IDbConnection connection, IDbTransaction transaction, RaffleEntry entry);

    /// <summary>Gives the free serials to the entries in the order that pick returns, once. Answers how many serials are gone, or null when it was drawn before.</summary>
    uint? Draw(int offerId, DateTimeOffset now, Func<int[], int[]> pick);

    /// <summary>Calls off the raffle of an offer that the shop no longer has.</summary>
    void Cancel(int offerId);

    /// <summary>The offers with players that wait for a draw.</summary>
    IReadOnlyCollection<int> Waiting();

    /// <summary>The entries that are decided but not handed over or paid back.</summary>
    IReadOnlyCollection<RaffleEntry> Decided();

    /// <summary>Takes the entry away. False when somebody else did.</summary>
    bool Settle(IDbConnection connection, IDbTransaction transaction, RaffleEntry entry);

    /// <summary>Gives a winner the furni and the badges of the offer that the player does not have. Null when somebody else did.</summary>
    RafflePrize? HandOver(RaffleEntry entry, ItemDefinition definition, IReadOnlyCollection<string> badgeCodes, DateTimeOffset now);

    /// <summary>Gives the money back to a player who is not online.</summary>
    bool PayBack(RaffleEntry entry);
}

public sealed class LimitedRaffleStore(IDatabase database) : ILimitedRaffleStore
{
    public RaffleEntryResult Enter(IDbConnection connection, IDbTransaction transaction, RaffleEntry entry)
    {
        // The row of the offer is the lock between the entries and the draw.
        var offer = connection.QuerySingleOrDefault<(uint Stack, uint Sold, long IsDrawn)?>(
            "SELECT stack, sold, drawn_at IS NOT NULL FROM catalog_offer_limited WHERE offer_id = @OfferId FOR UPDATE", entry, transaction);

        if (offer is not { IsDrawn: 0 } open) {
            return RaffleEntryResult.Closed;
        }

        if (open.Sold >= open.Stack) {
            return RaffleEntryResult.SoldOut;
        }

        if (connection.QuerySingle<int>("SELECT COUNT(*) FROM catalog_raffle_entries WHERE offer_id = @OfferId AND user_id = @UserId", entry, transaction) > 0) {
            return RaffleEntryResult.AlreadyEntered;
        }

        connection.Execute("""
            INSERT INTO catalog_raffle_entries (offer_id, user_id, furniture_id, extra_data, credits, points, points_type, entered_at)
            VALUES (@OfferId, @UserId, @FurnitureId, @ExtraData, @Credits, @Points, @PointsType, @enteredAt)
            """, new { entry.OfferId, entry.UserId, entry.FurnitureId, entry.ExtraData, entry.Credits, entry.Points, entry.PointsType, enteredAt = entry.EnteredAt.UtcDateTime }, transaction);

        return RaffleEntryResult.Entered;
    }

    public uint? Draw(int offerId, DateTimeOffset now, Func<int[], int[]> pick)
    {
        using var connection = database.Connection();
        connection.Open();
        using var transaction = connection.BeginTransaction();
        var offer = connection.QuerySingleOrDefault<(uint Stack, uint Sold, long IsDrawn)?>(
            "SELECT stack, sold, drawn_at IS NOT NULL FROM catalog_offer_limited WHERE offer_id = @offerId FOR UPDATE", new { offerId }, transaction);

        if (offer is not { IsDrawn: 0 } open) {
            return null;
        }

        var players = connection.Query<int>("SELECT user_id FROM catalog_raffle_entries WHERE offer_id = @offerId AND state = 'entered' ORDER BY user_id FOR UPDATE",
            new { offerId }, transaction).ToArray();
        var winners = pick(players).Take((int)Math.Min(open.Stack - open.Sold, int.MaxValue))
            .Select((userId, place) => new { offerId, userId, serial = open.Sold + 1 + (uint)place, open.Stack }).ToArray();

        connection.Execute("UPDATE catalog_raffle_entries SET state = 'lost' WHERE offer_id = @offerId AND state = 'entered'", new { offerId }, transaction);
        connection.Execute("UPDATE catalog_raffle_entries SET state = 'won', serial = @serial, series = @Stack WHERE offer_id = @offerId AND user_id = @userId", winners, transaction);
        var sold = open.Sold + (uint)winners.Length;
        connection.Execute("UPDATE catalog_offer_limited SET sold = @sold, drawn_at = @now WHERE offer_id = @offerId", new { offerId, sold, now = now.UtcDateTime }, transaction);
        transaction.Commit();

        return sold;
    }

    public void Cancel(int offerId)
    {
        using var connection = database.Connection();
        connection.Open();
        using var transaction = connection.BeginTransaction();
        connection.Query("SELECT offer_id FROM catalog_offer_limited WHERE offer_id = @offerId FOR UPDATE", new { offerId }, transaction);
        connection.Execute("UPDATE catalog_raffle_entries SET state = 'cancelled' WHERE offer_id = @offerId AND state = 'entered'", new { offerId }, transaction);
        transaction.Commit();
    }

    public IReadOnlyCollection<int> Waiting()
    {
        using var connection = database.Connection();

        return connection.Query<int>("SELECT DISTINCT offer_id FROM catalog_raffle_entries WHERE state = 'entered'").ToList();
    }

    public IReadOnlyCollection<RaffleEntry> Decided()
    {
        using var connection = database.Connection();

        return connection.Query<EntryRow>("""
            SELECT offer_id AS OfferId, user_id AS UserId, furniture_id AS FurnitureId, extra_data AS ExtraData, credits AS Credits, points AS Points,
                   points_type AS PointsType, TIMESTAMPDIFF(SECOND, '1970-01-01', entered_at) AS EnteredAt, state AS State, serial AS Serial, series AS Series
            FROM catalog_raffle_entries WHERE state <> 'entered' ORDER BY entered_at
            """).Select(row => new RaffleEntry(row.OfferId, row.UserId, row.FurnitureId, row.ExtraData, (int)row.Credits, (int)row.Points, (int)row.PointsType,
            DateTimeOffset.FromUnixTimeSeconds(row.EnteredAt), Enum.Parse<RaffleState>(row.State, ignoreCase: true), row.Serial, row.Series)).ToList();
    }

    public bool Settle(IDbConnection connection, IDbTransaction transaction, RaffleEntry entry) =>
        connection.Execute("DELETE FROM catalog_raffle_entries WHERE offer_id = @OfferId AND user_id = @UserId AND state <> 'entered'", entry, transaction) == 1;

    public RafflePrize? HandOver(RaffleEntry entry, ItemDefinition definition, IReadOnlyCollection<string> badgeCodes, DateTimeOffset now)
    {
        using var connection = database.Connection();
        connection.Open();
        using var transaction = connection.BeginTransaction();
        var membership = ClubRewardStore.LockMembership(connection, transaction, entry.UserId);

        if (!Settle(connection, transaction, entry)) {
            return null;
        }

        var item = ItemFactory.Insert(connection, transaction, definition, entry.UserId, entry.ExtraData, 0, entry.Serial, entry.Series);
        var owned = connection.Query<string>("SELECT badge_id FROM user_badges WHERE user_id = @UserId", entry, transaction).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var granted = badgeCodes.Where(code => !owned.Contains(code)).ToList();

        foreach (var code in granted) {
            BadgeStore.Grant(connection, transaction, entry.UserId, code);
        }

        ClubRewards.RecordSpending(connection, transaction, entry.UserId, entry.Credits, now, membership?.Active(entry.EnteredAt) == true);
        transaction.Commit();

        return new(item, granted);
    }

    public bool PayBack(RaffleEntry entry)
    {
        using var connection = database.Connection();
        connection.Open();
        using var transaction = connection.BeginTransaction();
        var credits = connection.QuerySingleOrDefault<int?>("SELECT credits FROM users WHERE id = @UserId FOR UPDATE", entry, transaction);

        if (credits is not { } balance || balance > int.MaxValue - entry.Credits || !Settle(connection, transaction, entry)) {
            return false;
        }

        connection.Execute("UPDATE users SET credits = credits + @Credits WHERE id = @UserId", entry, transaction);
        UserCurrencyStore.Add(connection, entry.UserId, entry.PointsType, entry.Points, transaction);
        transaction.Commit();

        return true;
    }

    private sealed class EntryRow
    {
        public int OfferId { get; set; }
        public int UserId { get; set; }
        public uint FurnitureId { get; set; }
        public string ExtraData { get; set; } = "";
        public uint Credits { get; set; }
        public uint Points { get; set; }
        public uint PointsType { get; set; }
        public long EnteredAt { get; set; }
        public string State { get; set; } = "";
        public uint Serial { get; set; }
        public uint Series { get; set; }
    }
}
