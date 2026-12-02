using Plus.Plugin.Protocol;
using Plus.Plugins;

namespace Plus.Tests.Plugins;

/// <summary>Stands for the plugin manager: it writes down what the game tells plugins and answers questions as the test says.</summary>
internal sealed class RecordingPluginEvents : IPluginEvents
{
    private readonly List<string> _seen = [];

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

    /// <summary>Forgets what was written down so far, for example the logins of a test's setup.</summary>
    public void Forget()
    {
        lock (_seen) {
            _seen.Clear();
        }
    }

    public void PlayerLoggedIn(in PlayerSnapshot player) => Add($"login {player.Id} {player.Name} {player.Look} {player.Gender} {player.Motto} room {player.RoomId}");

    public void PlayerLoggedOut(in PlayerSnapshot player) => Add($"logout {player.Id} {player.Name}");

    public void PlayerEnteredRoom(int playerId, int roomId, string roomName, int ownerId, string ownerName) => Add($"enter {playerId} room {roomId} {roomName} owner {ownerId} {ownerName}");

    public void PlayerLeftRoom(int playerId, int roomId) => Add($"leave {playerId} room {roomId}");

    public void PlayerChatted(int playerId, int roomId, string text, byte kind) => Add($"chat {playerId} room {roomId} {(PluginChatKind)kind}: {text}");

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
