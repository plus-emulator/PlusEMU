using Plus.HabboHotel.GameClients;

namespace Plus.HabboHotel.Games.SnowStorm;

/// <summary>A player from QuickJoin until they leave the lobby or game; looks are captured when they join.</summary>
internal sealed class SnowStormParticipant(GameClient session, int userId, string name, string figure, string gender, int roomId, int totalScore)
{
    public GameClient Session { get; } = session;

    public int UserId { get; } = userId;

    public string Name { get; } = name;

    public string Figure { get; } = figure;

    public string Gender { get; } = gender;

    /// <summary>The room the player was in when they joined (-1 for none), sent back in RejoinPreviousRoom.</summary>
    public int RoomId { get; } = roomId;

    public int TeamId { get; set; }

    public SnowStormEntry? Entry { get; set; }

    public void AddScore(int score) => Interlocked.Add(ref totalScore, score);

    public SnowStormLobbyPlayer LobbyPlayer()
    {
        var score = Volatile.Read(ref totalScore);

        return new(UserId, Name, Figure, Gender, TeamId, SnowStormSkill.Level(score), score, SnowStormSkill.ScoreToNextLevel(score));
    }

    public SnowStormArenaPlayer ArenaPlayer() => new(UserId, Name, Figure, Gender, TeamId);
}
