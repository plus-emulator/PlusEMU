namespace Plus.HabboHotel.Achievements.Resolutions;

public enum ResolutionFurniState
{
    NotStarted = 0,
    InProgress = 1,
    Achieved = 2,
    Failed = 3,
}

public enum ResolutionChoiceState
{
    Open = 0,
    AllLevelsDone = 1,
    AlreadyChosen = 2,
}

public sealed record ResolutionChoice(int AchievementId, int Level, string Badge, int TargetLevel, ResolutionChoiceState State);

public sealed record ResolutionProgress(uint ItemId, int AchievementId, string Badge, int Score, int ScoreNeeded, int SecondsLeft);

/// <summary>What a furni with a challenge offers.</summary>
public sealed record ResolutionFurni(int Days, int Levels, IReadOnlyList<string> Achievements)
{
    /// <summary>The level to reach: this many levels above the player, or the highest level when there are fewer.</summary>
    public AchievementLevel? Target(Achievement achievement, int level)
    {
        AchievementLevel? target = null;

        for (var step = 0; step < Levels && achievement.NextLevel(target?.Level ?? level) is { } next; step++) {
            target = next;
        }

        return target;
    }
}

public sealed record Resolution(uint ItemId, int UserId, string Group, int TargetLevel, DateTimeOffset EndsAt);

public sealed record ReachedResolution(uint ItemId, uint RoomId, int TargetLevel);
