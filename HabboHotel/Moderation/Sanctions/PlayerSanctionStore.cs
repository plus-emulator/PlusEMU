using Dapper;
using Plus.Database;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Moderation.Sanctions;

public sealed record PlayerSanction(SanctionStep Step, string Reason, string AddedBy, DateTimeOffset CreatedAt, DateTimeOffset ProbationEndsAt);

[Singleton]
public interface IPlayerSanctionStore
{
    void Add(int userId, PlayerSanction sanction);

    /// <summary>The sanctions whose probation still runs, newest first.</summary>
    IReadOnlyList<PlayerSanction> OnProbation(int userId, DateTimeOffset now);

    /// <summary>The players of the list who have a sanction whose probation still runs.</summary>
    IReadOnlySet<int> PlayersOnProbation(IReadOnlyCollection<int> userIds, DateTimeOffset now);

    DateTimeOffset? LastGivenAt(int userId);

    /// <summary>Ends the probation of the newest running sanction of the kind, so that it no longer counts.</summary>
    void End(int userId, SanctionKind kind, DateTimeOffset now);
}

public sealed class PlayerSanctionStore(IDatabase database) : IPlayerSanctionStore
{
    public void Add(int userId, PlayerSanction sanction)
    {
        using var connection = database.Connection();
        connection.Execute("""
            INSERT INTO user_sanctions (user_id, kind, hours, reason, added_by, created_at, probation_ends_at)
            VALUES (@userId, @kind, @Hours, @Reason, @AddedBy, @createdAt, @probationEndsAt)
            """, new
        {
            userId,
            kind = sanction.Step.Name,
            sanction.Step.Hours,
            sanction.Reason,
            sanction.AddedBy,
            createdAt = sanction.CreatedAt.UtcDateTime,
            probationEndsAt = sanction.ProbationEndsAt.UtcDateTime
        });
    }

    public IReadOnlyList<PlayerSanction> OnProbation(int userId, DateTimeOffset now)
    {
        using var connection = database.Connection();

        return [.. connection.Query<(string Kind, int Hours, string Reason, string AddedBy, DateTimeOffset CreatedAt, DateTimeOffset ProbationEndsAt)>("""
            SELECT kind, hours, reason, added_by, created_at, probation_ends_at FROM user_sanctions
            WHERE user_id = @userId AND probation_ends_at > @now ORDER BY id DESC
            """, new { userId, now = now.UtcDateTime })
            .Select(row => new PlayerSanction(SanctionStep.Stored(row.Kind, row.Hours), row.Reason, row.AddedBy, row.CreatedAt, row.ProbationEndsAt))];
    }

    public IReadOnlySet<int> PlayersOnProbation(IReadOnlyCollection<int> userIds, DateTimeOffset now)
    {
        if (userIds.Count == 0) {
            return new HashSet<int>();
        }

        using var connection = database.Connection();

        return connection.Query<int>("SELECT DISTINCT user_id FROM user_sanctions WHERE user_id IN @userIds AND probation_ends_at > @now",
            new { userIds, now = now.UtcDateTime }).ToHashSet();
    }

    public DateTimeOffset? LastGivenAt(int userId)
    {
        using var connection = database.Connection();

        return connection.ExecuteScalar<DateTimeOffset?>("SELECT MAX(created_at) FROM user_sanctions WHERE user_id = @userId", new { userId });
    }

    public void End(int userId, SanctionKind kind, DateTimeOffset now)
    {
        using var connection = database.Connection();
        connection.Execute("UPDATE user_sanctions SET probation_ends_at = @now WHERE user_id = @userId AND kind = @kind AND probation_ends_at > @now ORDER BY id DESC LIMIT 1",
            new { userId, kind = new SanctionStep(kind).Name, now = now.UtcDateTime });
    }
}
