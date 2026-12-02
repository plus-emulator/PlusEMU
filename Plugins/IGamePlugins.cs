using Microsoft.Extensions.Logging;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.Authentication;
using Plus.Plugin.Protocol;

namespace Plus.Plugins;

public enum PluginChatKind : byte
{
    Talk,
    Shout,
    Whisper,
}

/// <summary>
/// Where the game tells plugins what happened and asks them before it acts.
/// Every member is fast and never throws, also when no plugin runs.
/// </summary>
public interface IGamePlugins
{
    /// <summary>The player is logged in and the client can show what a plugin sends.</summary>
    void PlayerLoggedIn(Habbo habbo);

    void PlayerLoggedOut(Habbo habbo);

    void PlayerEnteredRoom(Habbo habbo, Room room, RoomUser avatar);

    void PlayerLeftRoom(RoomUser avatar, Room room);

    /// <summary>The room, or the other player of a whisper, saw this line.</summary>
    void PlayerChatted(Habbo habbo, Room room, string text, PluginChatKind kind);

    /// <summary>
    /// Asks the plugins before a chat line is shown. A plugin may change the text.
    /// Returns false when a plugin stopped the line. The player then has the plugin's reason as a whisper, when it gave one.
    /// </summary>
    bool PlayerChatting(Habbo habbo, Room room, PluginChatKind kind, ref string text);

    /// <summary>Asks the plugins before a player starts to walk. Returns false when a plugin stopped the walk.</summary>
    bool PlayerWalkRequested(Habbo habbo, Room room, int fromX, int fromY, int toX, int toY);
}

/// <summary>
/// Keeps the events about one player in an order that plugins can rely on:
/// logged in, then rooms entered and left one at a time, then logged out.
/// </summary>
public sealed class GamePlugins(ILogger<GamePlugins>? logger = null) : IGamePlugins
{
    private readonly Lock _order = new();
    private readonly Dictionary<int, Presence> _online = [];
    private volatile IPluginEvents? _events;

    internal void Attach(IPluginEvents events) => _events = events;

    /// <summary>
    /// Gives the players who are online to <paramref name="use"/>. No event about a player is sent while it runs,
    /// so the list and the events after it fit together.
    /// </summary>
    internal void WithOnlinePlayers(Action<IReadOnlyList<PlayerSnapshot>> use)
    {
        lock (_order) {
            use(_online.Values.Select(presence => Snapshot(presence.Habbo, presence.RoomId)).ToArray());
        }
    }

    public void PlayerLoggedIn(Habbo habbo)
    {
        try {
            lock (_order) {
                // A session that ended while it logged in is never told. Its logout came first and found nothing to end.
                if (habbo.HasDisconnected) {
                    return;
                }

                if (_online.TryGetValue(habbo.Id, out var known)) {
                    if (ReferenceEquals(known.Habbo, habbo)) {
                        return;
                    }

                    // The account logged in again before its old session was done. For plugins the old session ends first.
                    End(known);
                }

                _online[habbo.Id] = new(habbo);
                _events?.PlayerLoggedIn(Snapshot(habbo, 0));
            }
        }
        catch (Exception e) {
            Report(e);
        }
    }

    public void PlayerLoggedOut(Habbo habbo)
    {
        try {
            lock (_order) {
                if (_online.TryGetValue(habbo.Id, out var known) && ReferenceEquals(known.Habbo, habbo)) {
                    End(known);
                }
            }
        }
        catch (Exception e) {
            Report(e);
        }
    }

    public void PlayerEnteredRoom(Habbo habbo, Room room, RoomUser avatar)
    {
        try {
            lock (_order) {
                // An avatar that is already removed has number -1. Its removal came first and found nothing to leave.
                if (!_online.TryGetValue(habbo.Id, out var known) || !ReferenceEquals(known.Habbo, habbo) || ReferenceEquals(known.Avatar, avatar)
                    || Volatile.Read(ref avatar.InternalRoomId) < 0) {
                    return;
                }

                Leave(known);
                known.Avatar = avatar;
                known.RoomId = (int)room.Id;
                _events?.PlayerEnteredRoom(habbo.Id, known.RoomId, room.Name ?? "", room.OwnerId, room.OwnerName ?? "");
            }
        }
        catch (Exception e) {
            Report(e);
        }
    }

    public void PlayerLeftRoom(RoomUser avatar, Room room)
    {
        try {
            lock (_order) {
                if (_online.TryGetValue(avatar.UserId, out var known) && ReferenceEquals(known.Avatar, avatar)) {
                    Leave(known);
                }
            }
        }
        catch (Exception e) {
            Report(e);
        }
    }

    public void PlayerChatted(Habbo habbo, Room room, string text, PluginChatKind kind)
    {
        try {
            if (_events is not { } events) {
                return;
            }

            lock (_order) {
                // A line is told between "entered" and "left" of that room, never outside. A line said in the moment the player leaves is not told.
                if (_online.TryGetValue(habbo.Id, out var known) && ReferenceEquals(known.Habbo, habbo) && known.Avatar != null && known.RoomId == (int)room.Id) {
                    events.PlayerChatted(habbo.Id, known.RoomId, text, (byte)kind);
                }
            }
        }
        catch (Exception e) {
            Report(e);
        }
    }

    public bool PlayerChatting(Habbo habbo, Room room, PluginChatKind kind, ref string text)
    {
        string? reason = null;

        try {
            if (_events?.PlayerChatting(habbo.Id, (int)room.Id, text, (byte)kind) is not { } decision) {
                return true;
            }

            if (decision.Cancelled) {
                reason = decision.Reason;
            }
            else {
                text = decision.Text;
            }
        }
        catch (Exception e) {
            Report(e);
        }

        return reason == null || !Tell(habbo, reason);
    }

    public bool PlayerWalkRequested(Habbo habbo, Room room, int fromX, int fromY, int toX, int toY)
    {
        string? reason = null;

        try {
            if (_events?.PlayerWalkRequested(habbo.Id, (int)room.Id, fromX, fromY, toX, toY) is { Cancelled: true } decision) {
                reason = decision.Reason;
            }
        }
        catch (Exception e) {
            Report(e);
        }

        return reason == null || !Tell(habbo, reason);
    }

    private void End(Presence presence)
    {
        _online.Remove(presence.Habbo.Id);
        Leave(presence);
        _events?.PlayerLoggedOut(Snapshot(presence.Habbo, 0));
    }

    private void Leave(Presence presence)
    {
        if (presence.Avatar == null) {
            return;
        }

        var room = presence.RoomId;
        presence.Avatar = null;
        presence.RoomId = 0;
        _events?.PlayerLeftRoom(presence.Habbo.Id, room);
    }

    /// <summary>Tells the player why a plugin stopped the action. Returns true always: a reason that cannot be sent does not let the action through.</summary>
    private bool Tell(Habbo habbo, string reason)
    {
        try {
            if (reason.Length > 0) {
                habbo.Client?.SendWhisper(reason);
            }
        }
        catch (Exception e) {
            Report(e);
        }

        return true;
    }

    private static PlayerSnapshot Snapshot(Habbo habbo, int roomId) => new(habbo.Id, habbo.Username ?? "", habbo.Look ?? "", habbo.Gender ?? "", habbo.Motto ?? "", roomId);

    private void Report(Exception e) => logger?.LogError(e, "The plugins could not be told or asked about something in the game");

    private sealed class Presence(Habbo habbo)
    {
        public Habbo Habbo { get; } = habbo;
        public RoomUser? Avatar { get; set; }
        public int RoomId { get; set; }
    }
}

/// <summary>Tells the plugins when a player's session ends.</summary>
internal sealed class PluginLogoutTask(IGamePlugins? plugins = null) : IAuthenticationTask
{
    public void UserLoggedOut(Habbo habbo) => plugins?.PlayerLoggedOut(habbo);
}
