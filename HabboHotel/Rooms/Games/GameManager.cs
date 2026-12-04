using System.Collections.Concurrent;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Rooms.Games.Teams;

namespace Plus.HabboHotel.Rooms.Games;

public class GameManager
{
    private ConcurrentDictionary<uint, Item> _blueTeamItems;
    private ConcurrentDictionary<uint, Item> _greenTeamItems;
    private ConcurrentDictionary<uint, Item> _redTeamItems;
    private ConcurrentDictionary<uint, Item> _yellowTeamItems;
    private Room _room;
    private readonly TimeProvider _clock;
    private readonly Lock _scoreGate = new();

    // The last score of each team that plugins have not heard yet, with the avatar that changed it. One bit per team says which are waiting.
    private readonly (int Score, RoomUser? Scorer)[] _untold = new (int, RoomUser?)[5];
    private int _untoldTeams;

    public GameManager(Room room, TimeProvider clock)
    {
        _room = room;
        _clock = clock;
        Highscores = new(room, clock);
        Points = new int[5];
        _redTeamItems = new();
        _blueTeamItems = new();
        _greenTeamItems = new();
        _yellowTeamItems = new();
    }

    internal RoomHighscores Highscores { get; }

    public int[] Points { get; set; }

    public Team GetWinningTeam()
    {
        var winning = 1;
        var highestScore = 0;

        for (var i = 1; i < 5; i++) {
            if (Points[i] > highestScore) {
                highestScore = Points[i];
                winning = i;
            }
        }

        return (Team)winning;
    }

    /// <param name="scorer">The avatar whose action changed the score, when one did.</param>
    public void AddPointToTeam(Team team, int points, RoomUser? scorer = null)
    {
        var newPoints = Points[Convert.ToInt32(team)] += points;

        if (newPoints < 0) {
            newPoints = 0;
        }

        Points[Convert.ToInt32(team)] = newPoints;
        PublishScores(ScoreCounters(team));
        RecordScore(team, newPoints, scorer);
    }

    /// <summary>A score counter that a player resets sets its team score to 0.</summary>
    internal void ClearScore(Team team)
    {
        Points[Convert.ToInt32(team)] = 0;
        RecordScore(team, 0, null);
    }

    /// <summary>
    /// Tells plugins the last score of each team that changed. In a room pass the scores wait until the pass ends,
    /// so a burst of points gives one event per team, sent when the room lock is free.
    /// </summary>
    internal void TellScores()
    {
        if (Volatile.Read(ref _untoldTeams) == 0 || _room.Plugins is not { } plugins || Monitor.IsEntered(_room.NavigationSync)) {
            return;
        }

        lock (_scoreGate) {
            for (var team = 1; team < _untold.Length; team++) {
                if ((_untoldTeams & (1 << team)) != 0) {
                    plugins.GameScoreChanged(_room, (Team)team, _untold[team].Score, _untold[team].Scorer);
                }
            }

            _untoldTeams = 0;
            Array.Clear(_untold);
        }
    }

    private void RecordScore(Team team, int score, RoomUser? scorer)
    {
        if (team == Team.None || _room.Plugins is not { WantsGameScores: true }) {
            return;
        }

        lock (_scoreGate) {
            _untold[(int)team] = (score, scorer);
            _untoldTeams |= 1 << (int)team;
        }

        TellScores();
    }

    public void Reset()
    {
        Highscores.Invalidate();
        ZeroScores();
    }

    /// <summary>
    /// A Banzai or Freeze game start sets every team score and every Banzai and Freeze score counter to 0 in one update. The scores stay after the game ends.
    /// </summary>
    internal void ZeroScores()
    {
        var counters = new List<Item>();

        for (var team = 1; team < Points.Length; team++) {
            Points[team] = 0;
            counters.AddRange(ScoreCounters((Team)team));
        }

        PublishScores(counters);

        for (var team = 1; team < Points.Length; team++) {
            RecordScore((Team)team, 0, null);
        }
    }

    // The Banzai and Freeze score counters of one colour show the same number, and football goals and counters never change in a Banzai or Freeze game.
    private List<Item> ScoreCounters(Team team) =>
        [.. GetFurniItems(team).Values.Where(item => IsScoreCounter(item.Definition.InteractionType))];

    private void PublishScores(List<Item> counters)
    {
        foreach (var item in counters) {
            item.LegacyDataString = Points[Convert.ToInt32(item.Team)].ToString();
            item.UpdateState(true, false);
        }

        _room.SendObjectsData(counters);
    }

    internal List<Item> Gates(Team team) => [.. GetFurniItems(team).Values.Where(item => IsTeamGate(item.Definition.InteractionType))];

    private int GetScoreForTeam(Team team) => Points[Convert.ToInt32(team)];

    private ConcurrentDictionary<uint, Item> GetFurniItems(Team team)
    {
        switch (team) {
            default:
                return new();
            case Team.Blue:
                return _blueTeamItems;
            case Team.Green:
                return _greenTeamItems;
            case Team.Red:
                return _redTeamItems;
            case Team.Yellow:
                return _yellowTeamItems;
        }
    }

    private static bool IsScoreCounter(InteractionType type) => type is InteractionType.Banzaiscoreblue or InteractionType.Banzaiscoregreen
        or InteractionType.Banzaiscorered or InteractionType.Banzaiscoreyellow or InteractionType.Freezebluecounter
        or InteractionType.Freezegreencounter or InteractionType.Freezeredcounter or InteractionType.Freezeyellowcounter;

    internal static bool IsTeamGate(InteractionType type) => type is InteractionType.FreezeBlueGate or InteractionType.FreezeGreenGate
        or InteractionType.FreezeRedGate or InteractionType.FreezeYellowGate or InteractionType.Banzaigateblue or InteractionType.Banzaigatered
        or InteractionType.Banzaigategreen or InteractionType.Banzaigateyellow;

    public static Team TeamOf(InteractionType type) => type switch
    {
        InteractionType.FootballGoalRed or InteractionType.Footballcounterred or InteractionType.Banzaiscorered or InteractionType.Banzaigatered
            or InteractionType.Freezeredcounter or InteractionType.FreezeRedGate => Team.Red,
        InteractionType.FootballGoalGreen or InteractionType.Footballcountergreen or InteractionType.Banzaiscoregreen or InteractionType.Banzaigategreen
            or InteractionType.Freezegreencounter or InteractionType.FreezeGreenGate => Team.Green,
        InteractionType.FootballGoalBlue or InteractionType.Footballcounterblue or InteractionType.Banzaiscoreblue or InteractionType.Banzaigateblue
            or InteractionType.Freezebluecounter or InteractionType.FreezeBlueGate => Team.Blue,
        InteractionType.FootballGoalYellow or InteractionType.Footballcounteryellow or InteractionType.Banzaiscoreyellow or InteractionType.Banzaigateyellow
            or InteractionType.Freezeyellowcounter or InteractionType.FreezeYellowGate => Team.Yellow,
        _ => Team.None
    };

    public void AddFurnitureToTeam(Item item, Team team)
    {
        item.Team = team;

        switch (team) {
            case Team.Blue:
                _blueTeamItems.TryAdd(item.Id, item);
                break;
            case Team.Green:
                _greenTeamItems.TryAdd(item.Id, item);
                break;
            case Team.Red:
                _redTeamItems.TryAdd(item.Id, item);
                break;
            case Team.Yellow:
                _yellowTeamItems.TryAdd(item.Id, item);
                break;
        }
    }

    public void RemoveFurnitureFromTeam(Item item, Team team)
    {
        switch (team) {
            case Team.Blue:
                _blueTeamItems.TryRemove(item.Id, out item);
                break;
            case Team.Green:
                _greenTeamItems.TryRemove(item.Id, out item);
                break;
            case Team.Red:
                _redTeamItems.TryRemove(item.Id, out item);
                break;
            case Team.Yellow:
                _yellowTeamItems.TryRemove(item.Id, out item);
                break;
        }
    }

    public void LockGates()
    {
        foreach (var item in _redTeamItems.Values.ToList()) {
            LockGate(item);
        }

        foreach (var item in _greenTeamItems.Values.ToList()) {
            LockGate(item);
        }

        foreach (var item in _blueTeamItems.Values.ToList()) {
            LockGate(item);
        }

        foreach (var item in _yellowTeamItems.Values.ToList()) {
            LockGate(item);
        }
    }

    public void UnlockGates()
    {
        foreach (var item in _redTeamItems.Values.ToList()) {
            UnlockGate(item);
        }

        foreach (var item in _greenTeamItems.Values.ToList()) {
            UnlockGate(item);
        }

        foreach (var item in _blueTeamItems.Values.ToList()) {
            UnlockGate(item);
        }

        foreach (var item in _yellowTeamItems.Values.ToList()) {
            UnlockGate(item);
        }
    }

    private void LockGate(Item item)
    {
        if (IsTeamGate(item.Definition.InteractionType)) {
            _room.GetGameMap().SetFloorStatus(item.GetX, item.GetY, 0);
        }
    }

    private void UnlockGate(Item item)
    {
        if (IsTeamGate(item.Definition.InteractionType)) {
            _room.GetGameMap().SetFloorStatus(item.GetX, item.GetY, 1);
        }
    }

    public void StopGame()
    {
        StopGame(_clock.GetUtcNow());
    }

    internal void StopGame(DateTimeOffset stoppedAt) => _room.LastTimerResetAt = stoppedAt;

    public void Dispose()
    {
        Highscores.Dispose();
        Array.Clear(Points, 0, Points.Length);
        _redTeamItems.Clear();
        _blueTeamItems.Clear();
        _greenTeamItems.Clear();
        _yellowTeamItems.Clear();
        Points = null;
        _redTeamItems = null;
        _blueTeamItems = null;
        _greenTeamItems = null;
        _yellowTeamItems = null;
        _room = null;
    }
}
