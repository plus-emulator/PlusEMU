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
public sealed class GamePlugins : IGamePlugins
{
    internal void Attach(IPluginEvents events) => throw new NotImplementedException();

    /// <summary>
    /// Gives the players who are online to <paramref name="use"/>. No event about a player is sent while it runs,
    /// so the list and the events after it fit together.
    /// </summary>
    internal void WithOnlinePlayers(Action<IReadOnlyList<PlayerSnapshot>> use) => throw new NotImplementedException();

    public void PlayerLoggedIn(Habbo habbo) => throw new NotImplementedException();

    public void PlayerLoggedOut(Habbo habbo) => throw new NotImplementedException();

    public void PlayerEnteredRoom(Habbo habbo, Room room, RoomUser avatar) => throw new NotImplementedException();

    public void PlayerLeftRoom(RoomUser avatar, Room room) => throw new NotImplementedException();

    public void PlayerChatted(Habbo habbo, Room room, string text, PluginChatKind kind) => throw new NotImplementedException();

    public bool PlayerChatting(Habbo habbo, Room room, PluginChatKind kind, ref string text) => throw new NotImplementedException();

    public bool PlayerWalkRequested(Habbo habbo, Room room, int fromX, int fromY, int toX, int toY) => throw new NotImplementedException();
}

/// <summary>Tells the plugins when a player's session ends.</summary>
internal sealed class PluginLogoutTask(IGamePlugins plugins) : IAuthenticationTask
{
    public void UserLoggedOut(Habbo habbo) => throw new NotImplementedException();
}
