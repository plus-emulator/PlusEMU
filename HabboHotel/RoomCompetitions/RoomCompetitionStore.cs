using System.Data;
using Dapper;
using Plus.Database;
using Plus.HabboHotel.Campaigns;
using Plus.HabboHotel.CommunityGoals;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.RoomCompetitions;

[Singleton]
public interface IRoomCompetitionStore
{
    IReadOnlyList<RoomCompetition> Load();

    /// <summary>Null until the player accepted the rules or entered.</summary>
    OwnEntry? FindEntry(int competitionId, int userId);

    void AcceptRules(int competitionId, int userId);

    /// <summary>False when the player already has an entry or the room is one.</summary>
    bool Enter(int competitionId, int userId, uint roomId, DateTimeOffset at);

    bool IsEntered(int competitionId, uint roomId);

    bool HasVoted(int competitionId, int userId, uint roomId);

    int VotesOn(int competitionId, int userId, DateOnly day);

    /// <summary>False when the player voted for this room before or has no vote left that day.</summary>
    bool Vote(int competitionId, int userId, uint roomId, DateOnly day, int votesPerDay);

    int CountEntries(int competitionId);

    IReadOnlyList<uint> Entries(int competitionId, int skip, int take);

    uint? RandomEntry(int competitionId, uint exceptRoomId);

    /// <summary>The players with the most votes for their room.</summary>
    IReadOnlyList<HallOfFameEntry> Top(int competitionId, int count);
}

public sealed class RoomCompetitionStore(IDatabase database) : IRoomCompetitionStore
{
    public IReadOnlyList<RoomCompetition> Load()
    {
        using var connection = database.Connection();
        var furniture = connection.Query<(int CompetitionId, string ItemName)>("SELECT competition_id, item_name FROM room_competition_furniture ORDER BY item_name")
            .ToLookup(row => row.CompetitionId, row => row.ItemName);

        return [.. connection.Query<(int Id, string Code, int CampaignId, bool HasRules, int VotesPerDay, string VotingBadge, uint FirstRoomId)>(
                "SELECT id, code, campaign_id, has_rules, votes_per_day, voting_badge, CAST(first_room_id AS UNSIGNED) FROM room_competitions ORDER BY id")
            .Select(row => new RoomCompetition(row.Id, row.Code, new CampaignId(row.CampaignId), row.HasRules, row.VotesPerDay, row.VotingBadge, row.FirstRoomId, [.. furniture[row.Id]]))];
    }

    public OwnEntry? FindEntry(int competitionId, int userId)
    {
        using var connection = database.Connection();
        var rows = connection.Query<uint?>("SELECT CAST(room_id AS UNSIGNED) FROM room_competition_entries WHERE competition_id = @competitionId AND user_id = @userId",
            new { competitionId, userId }).ToList();

        return rows.Count == 0 ? null : new(rows[0]);
    }

    public void AcceptRules(int competitionId, int userId)
    {
        using var connection = database.Connection();
        connection.Execute("INSERT IGNORE INTO room_competition_entries (competition_id, user_id) VALUES (@competitionId, @userId)", new { competitionId, userId });
    }

    public bool Enter(int competitionId, int userId, uint roomId, DateTimeOffset at)
    {
        AcceptRules(competitionId, userId);

        using (var connection = database.Connection()) {
            // IGNORE: the room can already be the entry of another player.
            connection.Execute("UPDATE IGNORE room_competition_entries SET room_id = @roomId, entered_at = @at WHERE competition_id = @competitionId AND user_id = @userId AND room_id IS NULL",
                new { competitionId, userId, roomId, at = at.UtcDateTime });
        }

        return FindEntry(competitionId, userId)?.RoomId == roomId;
    }

    public bool IsEntered(int competitionId, uint roomId)
    {
        using var connection = database.Connection();

        return connection.QuerySingle<int>("SELECT COUNT(*) FROM room_competition_entries WHERE competition_id = @competitionId AND room_id = @roomId", new { competitionId, roomId }) != 0;
    }

    public bool HasVoted(int competitionId, int userId, uint roomId)
    {
        using var connection = database.Connection();

        return connection.QuerySingle<int>("SELECT COUNT(*) FROM room_competition_votes WHERE competition_id = @competitionId AND user_id = @userId AND room_id = @roomId",
            new { competitionId, userId, roomId }) != 0;
    }

    public int VotesOn(int competitionId, int userId, DateOnly day)
    {
        using var connection = database.Connection();

        return VotesOn(connection, null, competitionId, userId, day);
    }

    public bool Vote(int competitionId, int userId, uint roomId, DateOnly day, int votesPerDay)
    {
        using var connection = database.Connection();
        connection.Open();
        using var transaction = connection.BeginTransaction();
        // The lock on the player makes two votes at the same moment wait for each other, so the daily number holds.
        connection.Execute("SELECT id FROM users WHERE id = @userId FOR UPDATE", new { userId }, transaction);

        if (VotesOn(connection, transaction, competitionId, userId, day) >= votesPerDay) {
            return false;
        }

        var isCounted = connection.Execute("INSERT IGNORE INTO room_competition_votes (competition_id, user_id, room_id, voted_on) SELECT competition_id, @userId, room_id, @day " +
            "FROM room_competition_entries WHERE competition_id = @competitionId AND room_id = @roomId AND user_id <> @userId",
            new { competitionId, userId, roomId, day = Day(day) }, transaction) == 1;
        transaction.Commit();

        return isCounted;
    }

    public int CountEntries(int competitionId)
    {
        using var connection = database.Connection();

        return connection.QuerySingle<int>("SELECT COUNT(room_id) FROM room_competition_entries WHERE competition_id = @competitionId", new { competitionId });
    }

    public IReadOnlyList<uint> Entries(int competitionId, int skip, int take)
    {
        using var connection = database.Connection();

        return [.. connection.Query<uint>("SELECT CAST(room_id AS UNSIGNED) FROM room_competition_entries WHERE competition_id = @competitionId AND room_id IS NOT NULL " +
            "ORDER BY entered_at, room_id LIMIT @take OFFSET @skip", new { competitionId, skip, take })];
    }

    public uint? RandomEntry(int competitionId, uint exceptRoomId)
    {
        using var connection = database.Connection();

        return connection.QueryFirstOrDefault<uint?>("SELECT CAST(room_id AS UNSIGNED) FROM room_competition_entries WHERE competition_id = @competitionId AND room_id <> @exceptRoomId " +
            "ORDER BY RAND() LIMIT 1", new { competitionId, exceptRoomId });
    }

    public IReadOnlyList<HallOfFameEntry> Top(int competitionId, int count)
    {
        using var connection = database.Connection();

        return [.. connection.Query<(int UserId, string Username, string Look, int Votes)>("SELECT entry.user_id, username, look, " +
                "CAST((SELECT COUNT(*) FROM room_competition_votes AS vote WHERE vote.competition_id = entry.competition_id AND vote.room_id = entry.room_id) AS SIGNED) AS votes " +
                "FROM room_competition_entries AS entry JOIN users ON users.id = entry.user_id WHERE competition_id = @competitionId AND room_id IS NOT NULL " +
                "ORDER BY votes DESC, entered_at, entry.user_id LIMIT @count", new { competitionId, count })
            .Select((row, index) => new HallOfFameEntry(row.UserId, row.Username, row.Look, index + 1, row.Votes))];
    }

    private static int VotesOn(IDbConnection connection, IDbTransaction? transaction, int competitionId, int userId, DateOnly day) => connection.QuerySingle<int>(
        "SELECT COUNT(*) FROM room_competition_votes WHERE competition_id = @competitionId AND user_id = @userId AND voted_on = @day",
        new { competitionId, userId, day = Day(day) }, transaction);

    private static DateTime Day(DateOnly day) => day.ToDateTime(TimeOnly.MinValue);
}
