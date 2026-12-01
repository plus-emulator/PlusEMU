namespace Plus.Plugins;

/// <summary>Whose time budget a question to a plugin uses: a room, or a player outside a room.</summary>
internal readonly record struct HookScope(int RoomId, int PlayerId)
{
    public static HookScope Room(int roomId) => new(roomId, 0);

    public static HookScope Player(int playerId) => new(0, playerId);
}
