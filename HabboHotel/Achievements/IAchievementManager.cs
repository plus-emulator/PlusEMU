using Plus.HabboHotel.GameClients;

namespace Plus.HabboHotel.Achievements;

public interface IAchievementManager
{
    Dictionary<string, Achievement> Achievements { get; }
    Task Init();

    /// <summary>Raised after a player reached a level: the group name and the level.</summary>
    event Action<GameClient, string, int> LevelReached
    {
        add { }
        remove { }
    }

    bool ProgressAchievement(GameClient session, string group, int progress, bool fromBeginning = false);
    ICollection<Achievement> GetGameAchievements(int gameId);
}
