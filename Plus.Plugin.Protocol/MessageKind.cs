namespace Plus.Plugin.Protocol;

internal enum MessageKind : byte
{
    Hello = 1,
    Welcome = 2,
    PluginLoaded = 3,
    Register = 10,
    RegisterResult = 11,
    Invoke = 20,
    InvokeResult = 21,
    Event = 25,
    PlayersOnline = 26,
    PlayerData = 27,
    PlayersGone = 28,
    PlayerRights = 29,
    Hook = 30,
    HookResult = 31,

    /// <summary>The plugin process has connected its lines for questions.</summary>
    HookLinesReady = 32,
    Call = 40,
    CallResult = 41,
    Ping = 50,
    Pong = 51,
    Running = 52,
    Log = 53,
    Fatal = 54,
    Stuck = 55,
    HandlerFailed = 56,

    /// <summary>A message from a client part that the plugin could not take: no handler has its name, or its body does not fit the record.</summary>
    ClientDropped = 57,

    /// <summary>How many events and invokes of the emulator a plugin has handled so far, so the emulator knows how far behind it is.</summary>
    Handled = 58,
    Shutdown = 60,
    Game = 61,
}

internal enum RegistrationKind : byte
{
    Command = 1,
    Setting = 2,
    Text = 3,
    Event = 4,
    Hook = 5,

    /// <summary>A permission key that the plugin reads. Text is its description, Usage is "1" for a key with a number per rank.</summary>
    Permission = 6,

    /// <summary>A command that an RCON client can run. Its name starts with the plugin id and a dot.</summary>
    RconCommand = 7,
}

/// <summary>The events that the emulator sends. The names are the names of the SDK event records.</summary>
internal enum PluginEventType : ushort
{
    PlayerLoggedIn = 1,
    PlayerLoggedOut = 2,
    PlayerEnteredRoom = 3,
    PlayerLeftRoom = 4,
    PlayerChatted = 5,
    PlayerStepped = 6,
    FurniPlaced = 7,
    FurniMoved = 8,
    FurniRotated = 9,
    FurniPickedUp = 10,
    FurniUsed = 11,
    PurchaseCompleted = 12,
    TradeCompleted = 13,
    AchievementUnlocked = 14,
    GameScoreChanged = 15,
    RoomLoaded = 16,

    /// <summary>A player went idle or woke up. A state update and no SDK event: every plugin process gets it, so its players stay right.</summary>
    PlayerIdleChanged = 100,

    /// <summary>The name, look, gender or motto of a player changed. A state update like <see cref="PlayerIdleChanged"/>.</summary>
    PlayerChanged = 101,

    /// <summary>A ball went into a goal. It goes to every plugin that asked for it, after the goal.</summary>
    BallScored = 200,
}

/// <summary>The questions that the emulator asks. The names are the names of the SDK hook classes.</summary>
internal enum PluginHookType : ushort
{
    PlayerChatting = 1,
    PlayerWalkRequested = 2,
    FurniUsing = 3,
    FurniPlacing = 4,
    FurniMoving = 5,
    Purchasing = 6,
    RoomEntering = 7,

    /// <summary>A Wired effect of a plugin runs. The handler is the number of the box in the plugin.</summary>
    WiredEffect = 100,

    /// <summary>A Wired condition of a plugin is checked. The handler is the number of the box in the plugin.</summary>
    WiredCondition = 101,

    /// <summary>A step of a furni interaction of a plugin. The handler is the number of the interaction in the plugin.</summary>
    FurniInteraction = 200,
}

internal static partial class PluginChannel
{
    /// <summary>The plugin number of an event that no plugin asked for. The plugin process only updates what it knows about players.</summary>
    public const ushort NoPlugin = ushort.MaxValue;

    /// <summary>The largest JSON body of a message from a client part, in bytes.</summary>
    public const int LargestFromClient = 8 * 1024;

    /// <summary>The largest JSON body of a message to a client part, in bytes.</summary>
    public const int LargestToClient = 64 * 1024;

    /// <summary>True for the name of a message between a plugin and its client part: the plugin id, a dot, then 1 to 64 letters, digits, dots, hyphens and underscores.</summary>
    public static bool IsMessageName(string name) => MessageNameRule().IsMatch(name);

    /// <summary>True when the message name starts with the id of this plugin and a dot.</summary>
    public static bool IsMessageOf(string pluginId, string name) =>
        IsMessageName(name) && name.Length > pluginId.Length && name[pluginId.Length] == '.' && name.StartsWith(pluginId, StringComparison.Ordinal);

    [System.Text.RegularExpressions.GeneratedRegex(@"^[a-z][a-z0-9]{2,23}\.[A-Za-z0-9_.-]{1,64}\z")]
    private static partial System.Text.RegularExpressions.Regex MessageNameRule();
}

internal enum InvokeKind : byte
{
    Start = 1,
    Stop = 2,
    Command = 3,
    SettingChanged = 4,
    TextChanged = 5,

    /// <summary>A message from the client part of a player. It goes in order with the events of the plugin.</summary>
    ClientMessage = 6,

    /// <summary>The client part of the plugin became ready for a player.</summary>
    ClientReady = 7,

    /// <summary>An RCON command of the plugin. The text of the result is the answer for the RCON client.</summary>
    Rcon = 8,
}

internal enum CallKind : ushort
{
    PlayerWhisper = 1,
    PlayerAlert = 2,
    StorageDeclare = 10,
    StorageQuery = 11,
    StorageBegin = 12,
    StorageCommit = 13,
    StorageRollback = 14,
    PlayerDataSave = 15,

    /// <summary>Gives currency, or takes it with a negative amount. Needs a once-only key.</summary>
    PlayerCurrency = 20,
    PlayerBadge = 21,

    /// <summary>Public data of players by id or by name, online or not.</summary>
    PlayerProfiles = 22,

    /// <summary>Gives furni to the inventory. Needs a once-only key.</summary>
    PlayerFurni = 23,

    /// <summary>Answers 1 when the hotel took the look, 0 when it refused it.</summary>
    PlayerLook = 24,
    PlayerMotto = 25,
    PlayerEffect = 26,
    PlayerKick = 27,
    PlayerMute = 28,
    PlayerBan = 29,
    PlayerBubble = 30,
    PlayerFurniCount = 31,

    /// <summary>The chat commands that a player who is online may use. The answer is empty for a player who is not online.</summary>
    PlayerCommands = 32,

    /// <summary>Shows an effect on the avatar of a player in its room, without the effect inventory. 0 takes it off.</summary>
    PlayerShowEffect = 33,

    /// <summary>Whether another player is on the friend list of a player who is online. The answer is false for a player who is not online.</summary>
    PlayerIsFriend = 34,

    /// <summary>The friend categories that the friend list of a player who is online shows until the player logs out.</summary>
    PlayerFriendCategories = 35,

    /// <summary>Deletes furni from the inventory of a player who is online, all or none. The answer is 1 when they are deleted and 0 when the hotel refused.</summary>
    PlayerFurniDelete = 36,

    /// <summary>A message to the client part of a player.</summary>
    ClientSend = 40,

    /// <summary>The Wired boxes of a plugin, while it starts. The answer has one outcome per box, with its editor code as the value.</summary>
    WiredRegister = 100,

    /// <summary>Fires a Wired trigger of the plugin in a room, from code on the plugin's queue.</summary>
    WiredFireTrigger = 101,

    /// <summary>A room, loaded or not. Not found when the room does not exist.</summary>
    RoomFind = 200,

    /// <summary>A whole loaded room in one answer. Not found when the room is not loaded.</summary>
    RoomSnapshot = 201,

    /// <summary>Places furni from the inventory of a player who is in the room. The answer has one failure per furni that was not placed.</summary>
    RoomPlace = 202,
    RoomMove = 203,
    RoomPickUp = 204,

    /// <summary>Creates a room. The answer is the id of the new room.</summary>
    RoomCreate = 205,
    RoomCopy = 206,
    RoomSetOwner = 207,
    RoomSendPlayer = 208,

    /// <summary>A furniture definition by id or by item name.</summary>
    FurniDefinition = 209,

    /// <summary>Adds avatars without an account to a loaded room. The answer has their ids.</summary>
    RoomAddAvatars = 210,

    /// <summary>Removes avatars that the plugin added. The answer has how many left.</summary>
    RoomRemoveAvatars = 211,

    /// <summary>Makes avatars that the plugin added walk or talk. The answer has one failure per avatar that did not.</summary>
    RoomOrderAvatars = 212,

    /// <summary>
    /// The furni interactions, balls and furniture rows of a plugin, while it starts. The answer has one outcome per item.
    /// The value of a row is "added" or "exists".
    /// </summary>
    FurniRegister = 220,

    /// <summary>New numbers for balls that the plugin registered, after a setting of the plugin changed.</summary>
    BallTune = 221,

    /// <summary>
    /// The catalogue pages with an id above the cursor, as many as go in one part, with the revision of the load they come from.
    /// The highest cursor asks for the revision alone.
    /// </summary>
    CatalogRead = 230,

    /// <summary>A text after the word filter of the hotel, and after the one of a loaded room. Room 0 is no room.</summary>
    WordFilterCheck = 231,

    /// <summary>A text as each player sees it who hides a word of it with their own word filter.</summary>
    WordFilterHide = 232,
}

/// <summary>How a column is stored. A cell carries a number or a text; the column type says how to read it.</summary>
internal enum ColumnType : byte
{
    /// <summary>0 or 1 in the number.</summary>
    Bool = 1,
    Int = 2,
    Long = 3,

    /// <summary>The bits of the double in the number.</summary>
    Double = 4,
    Text = 5,

    /// <summary>UTC ticks in the number.</summary>
    Time = 6,
}

internal enum TableOp : byte
{
    /// <summary>Arguments: the key. Answer: no row or one row.</summary>
    Get = 1,

    /// <summary>Rows: one key per row. Answer: the rows that exist.</summary>
    GetMany = 2,

    /// <summary>Column, arguments: from and to. Answer: rows in the order of the column.</summary>
    Range = 3,

    /// <summary>Column, arguments: the value.</summary>
    Where = 4,

    /// <summary>Column and limit. Answer: the rows with the highest values first.</summary>
    Top = 5,

    /// <summary>Answer: the number of rows.</summary>
    Count = 6,

    /// <summary>Rows: one full row. Adds it or replaces the row with the same key.</summary>
    Upsert = 7,

    /// <summary>Column, arguments: the key and then the amount. Answer: the new value.</summary>
    Add = 8,

    /// <summary>Arguments: the key. Answer: 1 when a row was removed.</summary>
    Delete = 9,
}

internal enum CallStatus : byte
{
    Ok = 0,
    NotFound = 1,
    Invalid = 2,
    RateLimited = 3,
    TooDeep = 4,
    Unavailable = 5,
    AlreadyDone = 6,
    Failed = 7,
}

internal enum HookStatus : byte
{
    Answered = 0,
    Failed = 1,
    Unknown = 2,
}

internal enum PluginLogLevel : byte
{
    Debug = 0,
    Information = 1,
    Warning = 2,
    Error = 3,
}
