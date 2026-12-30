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

    internal static (long Spent, long Rewarded, long Missed) KickbackTotals(IDbConnection connection, int id, DateTime start, DateTime end)
    {
        var spent = connection.ExecuteScalar<long>(
            "SELECT COALESCE(SUM(credits), 0) FROM club_credit_spending WHERE user_id = @id AND spent_at >= @start AND spent_at < @end",
            new { id, start, end });
        var rewarded = connection.ExecuteScalar<long>(
            "SELECT COALESCE(SUM(streak_bonus + spending_bonus), 0) FROM club_paydays WHERE user_id = @id AND paid = 1", new { id });
        var missed = connection.ExecuteScalar<long>(
            "SELECT COALESCE(SUM(streak_bonus + spending_bonus), 0) FROM club_paydays WHERE user_id = @id AND paid = 0", new { id });

        return (spent, rewarded, missed);
    }

    internal static IntervalStartRow[] MembershipStarts(IDbConnection connection) =>
        connection.Query<IntervalStartRow>("SELECT user_id AS UserId, MIN(started_at) AS Started FROM club_membership_intervals GROUP BY user_id").ToArray();

    internal sealed class IntervalStartRow
    {
        public int UserId { get; set; }
        public DateTimeOffset Started { get; set; }
    }

    internal static DateTimeOffset? LastPayday(IDbConnection connection, int id) =>
        connection.ExecuteScalar<DateTimeOffset?>("SELECT MAX(payday) FROM club_paydays WHERE user_id = @id", new { id });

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
