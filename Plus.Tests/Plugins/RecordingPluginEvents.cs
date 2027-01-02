using Plus.Plugin.Protocol;
using Plus.Plugins;

namespace Plus.Tests.Plugins;

/// <summary>Stands for the plugin manager: it writes down what the game tells plugins and answers questions as the test says.</summary>
internal sealed class RecordingPluginEvents : IPluginEvents
{
    private readonly List<string> _seen = [];
    private readonly List<int> _chatTargets = [];
    private readonly List<int[]> _chatHeardBy = [];

    public Func<string, ChatDecision>? Chat { get; set; }
    public Func<int, int, WalkDecision>? Walk { get; set; }
    public bool Fail { get; set; }

    /// <summary>Runs when the game tells or asks something, so a test can look at the game at that moment.</summary>
    public Action<string>? Told { get; set; }

    public string[] Seen
    {
        get
        {
            lock (_seen) {
                return [.. _seen];
            }
        }
    }

    /// <summary>The target of each chat line that was told, 0 for a line without one.</summary>
    public int[] ChatTargets
    {
        get
        {
            lock (_seen) {
                return [.. _chatTargets];
            }
        }
    }

    /// <summary>The players who heard each chat line that was told.</summary>
    public int[][] ChatHeardBy
    {
        get
        {
            lock (_seen) {
                return [.. _chatHeardBy];
            }
        }
    }

    /// <summary>Forgets what was written down so far, for example the logins of a test's setup.</summary>
    public void Forget()
    {
        lock (_seen) {
            _seen.Clear();
        }
    }

    public void PlayerLoggedIn(in PlayerSnapshot player) => Add($"login {player.Id} {player.Name} {player.Look} {player.Gender} {player.Motto} room {player.RoomId}");

    public void PlayerLoggedOut(in PlayerSnapshot player) => Add($"logout {player.Id} {player.Name}");

    public void ClientMessage(int playerId, string name, int request, ReadOnlySpan<byte> body) => Add($"message {playerId} {name} {request} {System.Text.Encoding.UTF8.GetString(body)}");

    public Task<IReadOnlyList<PluginPhoto>> PhotoAsync(int playerId)
    {
        Add($"photo {playerId}");

        return Task.FromResult<IReadOnlyList<PluginPhoto>>([new("lamps", default)]);
    }

    public void PlayerEnteredRoom(int playerId, int roomId, string roomName, int ownerId, string ownerName) => Add($"enter {playerId} room {roomId} {roomName} owner {ownerId} {ownerName}");

    public void PlayerLeftRoom(int playerId, int roomId) => Add($"leave {playerId} room {roomId}");

    public void PlayerChatted(int playerId, int roomId, string text, byte kind, int targetId = 0, IReadOnlyList<int>? heardBy = null)
    {
        lock (_seen) {
            _chatTargets.Add(targetId);
            _chatHeardBy.Add([.. heardBy ?? []]);
        }

        Add($"chat {playerId} room {roomId} {(PluginChatKind)kind}: {text}");
    }

    public ChatDecision PlayerChatting(int playerId, int roomId, string text, byte kind)
    {
        Add($"chatting {playerId} room {roomId} {(PluginChatKind)kind}: {text}");

        return Chat?.Invoke(text) ?? new(false, "", text);
    }

    public WalkDecision PlayerWalkRequested(int playerId, int roomId, int fromX, int fromY, int toX, int toY)
    {
        Add($"walk {playerId} room {roomId} {fromX},{fromY} to {toX},{toY}");

        return Walk?.Invoke(toX, toY) ?? new(false, "");
    }

    /// <summary>Which of the furni, purchase and room entry questions a plugin answers. None unless the test says otherwise.</summary>
    public Func<PluginHookType, bool> Asked { get; set; } = _ => false;

    /// <summary>Answers those questions. It gets the line that was written down for the question.</summary>
    public Func<string, HookDecision>? Answer { get; set; }

    /// <summary>The questions in full, in the order they were asked.</summary>
    public List<object> Questions { get; } = [];

    public bool Asks(PluginHookType type) => Asked(type);

    public HookDecision FurniUsing(in FurniChange use) =>
        Decide(use, $"using {use.PlayerId} room {use.RoomId} furni {use.Furni.Id} at {use.Furni.X},{use.Furni.Y}");

    public HookDecision FurniPlacing(in FurniPlacement placement) =>
        Decide(placement, $"placing {placement.PlayerId} room {placement.RoomId} def {placement.Furni.Id} at {placement.X},{placement.Y} rot {placement.Rotation}");

    public HookDecision FurniMoving(in FurniMove move) =>
        Decide(move, $"moving {move.PlayerId} room {move.RoomId} furni {move.Furni.Id} from {move.Furni.X},{move.Furni.Y} rot {move.Furni.Rotation} to {move.X},{move.Y} rot {move.Rotation}");

    public HookDecision Purchasing(in PurchaseRequest purchase) =>
        Decide(purchase, $"purchasing {purchase.PlayerId} page {purchase.PageId} offer {purchase.OfferId} {purchase.OfferName} x{purchase.Amount}");

    public HookDecision RoomEntering(in PlayerRoomEntry entry) =>
        Decide(entry, $"entering {entry.PlayerId} room {entry.RoomId} {entry.RoomName} owner {entry.OwnerId} {entry.OwnerName}");

    private HookDecision Decide(object question, string line)
    {
        lock (_seen) {
            Questions.Add(question);
        }

        Add(line);

        return Answer?.Invoke(line) ?? new(false, "");
    }

    /// <summary>Which events a plugin asked for. All of them unless the test says otherwise.</summary>
    public Func<PluginEventType, bool> Wanted { get; set; } = _ => true;

    /// <summary>The furni events in full, in the order they were told.</summary>
    public List<FurniChange> FurniChanges { get; } = [];

    public bool Wants(PluginEventType type) => Wanted(type);

    public void BallScored(in BallGoal goal) => Add($"goal room {goal.RoomId} ball {goal.Ball.Id} team {goal.Team} player {goal.PlayerId}");

    public void PlayerStepped(in StepLine step) => Add($"step {step.PlayerId} room {step.RoomId} avatar {step.Avatar} {step.FromX},{step.FromY} to {step.ToX},{step.ToY}");

    public void FurniChanged(PluginEventType type, in FurniChange change)
    {
        lock (_seen) {
            FurniChanges.Add(change);
        }

        var furni = change.Furni;
        var from = type switch
        {
            PluginEventType.FurniMoved => $" from {change.FromX},{change.FromY}",
            PluginEventType.FurniRotated => $" from rot {change.OldRotation}",
            _ => "",
        };
        Add($"{type} {change.PlayerId} room {change.RoomId} furni {furni.Id} at {furni.X},{furni.Y} rot {furni.Rotation}{from}");
    }

    public void PurchaseCompleted(in PurchaseLine purchase) =>
        Add($"purchase {purchase.PlayerId} page {purchase.PageId} offer {purchase.OfferId} {purchase.OfferName} x{purchase.Amount} credits {purchase.Credits} points {purchase.Points} type {purchase.PointsType}");

    public void TradeCompleted(int firstId, int secondId, int roomId) => Add($"trade {firstId} {secondId} room {roomId}");

    public void AchievementUnlocked(int playerId, string achievement, int level) => Add($"achievement {playerId} {achievement} level {level}");

    public void GameScoreChanged(int roomId, byte team, int score, int playerId) => Add($"score room {roomId} {(Plus.HabboHotel.Rooms.Games.Teams.Team)team} {score} by {playerId}");

    public void RoomLoaded(int roomId, string roomName, int ownerId, string ownerName) => Add($"loaded room {roomId} {roomName} owner {ownerId} {ownerName}");

    /// <summary>False for a hotel where no plugin process runs.</summary>
    public bool HasProcesses { get; set; } = true;

    public void PlayerIdleChanged(int playerId, bool idle) => Add($"{(idle ? "idle" : "awake")} {playerId}");

    public void PlayerChanged(in PlayerChange change) => Add($"changed {change.PlayerId} {change.Name} {change.Look} {change.Gender} {change.Motto}");

    private void Add(string line)
    {
        if (Fail) {
            throw new InvalidOperationException("the plugin layer failed on purpose");
        }

        lock (_seen) {
            _seen.Add(line);
        }

        Told?.Invoke(line);
    }
}
