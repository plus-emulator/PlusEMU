using System.Data;
using Dapper;
using Plus.Database;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Helpers;

public sealed record ClosedHelpCase(
    HelpRequestType Type,
    int RequesterId,
    int HelperId,
    string Description,
    DateTimeOffset AskedAt,
    DateTimeOffset StartedAt,
    DateTimeOffset EndedAt,
    HelpEnd End,
    bool? WasHelpful,
    bool IsReported,
    IReadOnlyList<HelpMessage> Messages);

[Singleton]
public interface IHelpCaseStore
{
    /// <summary>
    /// Keeps a closed case with its chat. Returns true when the helper earned the reward: the player was happy, the helper is below
    /// the limit of the day and got no reward for the same player that day.
    /// </summary>
    bool Save(ClosedHelpCase help, int rewardDailyLimit);
}

public sealed class HelpCaseStore(IDatabase database) : IHelpCaseStore
{
    public bool Save(ClosedHelpCase help, int rewardDailyLimit)
    {
        using var connection = database.Connection();
        connection.Open();
        using var transaction = connection.BeginTransaction();
        // The lock on the helper makes two cases that end together count one after the other.
        connection.Execute("SELECT id FROM users WHERE id = @HelperId FOR UPDATE", help, transaction);
        var isRewarded = help.WasHelpful == true && IsRewardOpen(connection, transaction, help, rewardDailyLimit);
        var caseId = connection.QuerySingle<int>("""
            INSERT INTO helper_cases (type, requester_id, helper_id, description, asked_at, started_at, ended_at, end_reason, helpful, reported, rewarded)
            VALUES (@Type, @RequesterId, @HelperId, @Description, @AskedAt, @StartedAt, @EndedAt, @End, @WasHelpful, @IsReported, @isRewarded) RETURNING id
            """, new
        {
            help.Type,
            help.RequesterId,
            help.HelperId,
            help.Description,
            AskedAt = help.AskedAt.UtcDateTime,
            StartedAt = help.StartedAt.UtcDateTime,
            EndedAt = help.EndedAt.UtcDateTime,
            help.End,
            help.WasHelpful,
            help.IsReported,
            isRewarded
        }, transaction);
        connection.Execute("INSERT INTO helper_messages (case_id, user_id, message, sent_at) VALUES (@caseId, @UserId, @Text, @SentAt)",
            help.Messages.Select(message => new { caseId, message.UserId, message.Text, SentAt = message.SentAt.UtcDateTime }), transaction);
        transaction.Commit();

        return isRewarded;
    }

    private static bool IsRewardOpen(IDbConnection connection, IDbTransaction transaction, ClosedHelpCase help, int dailyLimit)
    {
        var day = help.EndedAt.UtcDateTime.Date;
        var (rewards, sameRequester) = connection.QuerySingle<(int, int)>("""
            SELECT COUNT(*), COUNT(IF(requester_id = @RequesterId, 1, NULL)) FROM helper_cases
            WHERE helper_id = @HelperId AND rewarded AND ended_at >= @day AND ended_at < @nextDay
            """, new { help.RequesterId, help.HelperId, day, nextDay = day.AddDays(1) }, transaction);

        return rewards < dailyLimit && sameRequester == 0;
    }
}
