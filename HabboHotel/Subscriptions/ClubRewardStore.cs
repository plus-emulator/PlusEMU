using System.Data;
using Dapper;

namespace Plus.HabboHotel.Subscriptions;

internal static class ClubRewardStore
{
    internal static Dictionary<int, int> GiftRequirements(IDbConnection connection) =>
        connection.Query<(int Id, int Days)>("SELECT offer_id, days_required FROM club_gift_offers WHERE enabled = 1 AND days_required >= 0")
            .ToDictionary(row => row.Id, row => row.Days);

    internal static ClubMembership? LockMembership(IDbConnection connection, IDbTransaction transaction, int id)
    {
        connection.ExecuteScalar<int>("SELECT id FROM users WHERE id = @id FOR UPDATE", new { id }, transaction);
        var row = connection.QuerySingleOrDefault<ClubMembershipRow>(
            "SELECT " + ClubMembershipRow.Columns + " FROM user_club_memberships WHERE user_id = @id FOR UPDATE", new { id }, transaction);

        return row?.ToMembership();
    }

    internal static int? LockGiftOffer(IDbConnection connection, IDbTransaction transaction, int id) =>
        connection.ExecuteScalar<int?>("SELECT days_required FROM club_gift_offers WHERE offer_id = @id AND enabled = 1 FOR UPDATE",
            new { id }, transaction);

    internal static void RecordGift(IDbConnection connection, IDbTransaction transaction, int id, int number, int offer, DateTimeOffset now)
    {
        connection.Execute("INSERT INTO club_gift_claims (user_id, gift_number, offer_id, claimed_at) VALUES (@id, @number, @offer, @now)",
            new { id, number, offer, now = now.UtcDateTime }, transaction);
    }

    internal static uint CreateGiftItem(IDbConnection connection, IDbTransaction transaction, int user, uint item) =>
        connection.ExecuteScalar<uint>("INSERT INTO items (user_id, base_item, extra_data) VALUES (@user, @item, ''); SELECT LAST_INSERT_ID()",
            new { user, item }, transaction);

    internal static void IncrementGiftsClaimed(IDbConnection connection, IDbTransaction transaction, int id)
    {
        connection.Execute("UPDATE user_club_memberships SET gifts_claimed = gifts_claimed + 1 WHERE user_id = @id", new { id }, transaction);
    }

    internal static void RecordSpending(IDbConnection connection, IDbTransaction? transaction, int userId, int credits, DateTimeOffset now)
    {
        connection.Execute("INSERT INTO club_credit_spending (user_id, credits, spent_at) VALUES (@userId, @credits, @now)",
            new { userId, credits, now = now.UtcDateTime }, transaction);
    }

    internal static (long Spent, long Rewarded, long Missed) KickbackTotals(IDbConnection connection, int id, DateTime start, DateTime end) =>
        connection.QuerySingle<(long, long, long)>("""
            SELECT (SELECT COALESCE(SUM(credits), 0) FROM club_credit_spending
                    WHERE user_id = @id AND spent_at >= @start AND spent_at < @end),
                   COALESCE(SUM(IF(paid = 1, streak_bonus + spending_bonus, 0)), 0),
                   COALESCE(SUM(IF(paid = 0, streak_bonus + spending_bonus, 0)), 0)
            FROM club_paydays WHERE user_id = @id
            """, new { id, start, end });

    internal static IEnumerable<PaydayRow> PaydaySchedule(IDbConnection connection) =>
        connection.Query<PaydayRow>("""
            SELECT m.user_id AS UserId, m.started AS Started, p.last_payday AS LastPayday
            FROM (SELECT user_id, MIN(started_at) AS started FROM club_membership_intervals GROUP BY user_id) m
            LEFT JOIN (SELECT user_id, MAX(payday) AS last_payday FROM club_paydays GROUP BY user_id) p ON p.user_id = m.user_id
            ORDER BY m.user_id
            """);

    internal sealed class PaydayRow
    {
        public int UserId { get; set; }
        public DateTimeOffset Started { get; set; }
        public DateTimeOffset? LastPayday { get; set; }
    }

    internal static bool LockForPayday(IDbConnection connection, IDbTransaction transaction, int userId, DateTime due)
    {
        if (connection.ExecuteScalar<int?>("SELECT id FROM users WHERE id = @userId FOR UPDATE", new { userId }, transaction) == null) {
            return false;
        }

        return connection.ExecuteScalar<int>("SELECT COUNT(*) FROM club_paydays WHERE user_id = @userId AND payday = @due",
            new { userId, due }, transaction) <= 0;
    }

    internal static DateTimeOffset? ActiveSince(IDbConnection connection, IDbTransaction transaction, int userId, DateTime due) =>
        connection.ExecuteScalar<DateTimeOffset?>(
            "SELECT MIN(started_at) FROM club_membership_intervals WHERE user_id = @userId AND started_at <= @due AND expires_at > @due",
            new { userId, due }, transaction);

    internal static long Spending(IDbConnection connection, IDbTransaction transaction, int userId, DateTime start, DateTime due) =>
        connection.ExecuteScalar<long>(
            "SELECT COALESCE(SUM(credits), 0) FROM club_credit_spending WHERE user_id = @userId AND spent_at >= @start AND spent_at < @due",
            new { userId, start, due }, transaction);

    internal static void RecordPayday(IDbConnection connection, IDbTransaction transaction, int userId, DateTime due,
        int spent, int streakBonus, int spendingBonus, bool paid)
    {
        connection.Execute("INSERT INTO club_paydays (user_id, payday, spent, streak_bonus, spending_bonus, paid) " +
            "VALUES (@userId, @due, @spent, @streakBonus, @spendingBonus, @paid)",
            new { userId, due, spent, streakBonus, spendingBonus, paid }, transaction);
    }
}
