using Plus.HabboHotel.Users.Grants;
using Plus.Plugin.Protocol;
using Plus.Plugins.Storage;

namespace Plus.Plugins;

internal sealed record PluginCommand(string Name, string Description, string Usage, string Permission);

/// <summary>How a call of a plugin ended in the hotel. The text is for the plugin author and names nothing of the emulator's inside.</summary>
internal readonly record struct CallOutcome(CallStatus Status, string Text = "")
{
    public static implicit operator CallOutcome(CallStatus status) => new(status);
}

/// <summary>
/// What plugins can reach in the hotel. The plugin manager talks to the game only through this,
/// so it can be tested without a running hotel.
/// </summary>
internal interface IPluginEnvironment
{
    /// <summary>Adds a chat command for a plugin. Returns false with a reason when the name is taken.</summary>
    bool TryAddCommand(string pluginId, PluginCommand command, out string error);

    void RemoveCommand(string pluginId, string name);

    /// <summary>Returns the value the owner set, or stores the default and returns it.</summary>
    string EnsureSetting(string key, string defaultValue);

    string EnsureText(string key, string defaultValue);

    CallStatus Whisper(int playerId, string text);
    CallStatus Alert(int playerId, string text);

    void Log(string pluginId, PluginLogLevel level, string message);

    /// <summary>
    /// Gives the players who are online right now to <paramref name="use"/>. No event about a player is sent while it runs,
    /// so the list and the events after it fit together.
    /// </summary>
    void WithOnlinePlayers(Action<IReadOnlyList<PlayerSnapshot>> use) => use([]);

    /// <summary>The same list, with the ids of the players whose avatar is idle.</summary>
    void WithOnlinePlayers(Action<IReadOnlyList<PlayerSnapshot>, IReadOnlyList<int>> use) => WithOnlinePlayers(players => use(players, []));

    /// <summary>Gives currency to a player, or takes it with a negative amount. Works for a player who is offline too.</summary>
    /// <param name="type">The currency number of the client: -1 credits, 0 duckets, 5 diamonds.</param>
    Task<CallOutcome> ChangeCurrencyAsync(int playerId, int type, int amount, PluginGrantKey? key = null) => Task.FromResult<CallOutcome>(CallStatus.Unavailable);

    Task<CallOutcome> ChangeBadgeAsync(int playerId, string badge, bool take, PluginGrantKey? key = null) => Task.FromResult<CallOutcome>(CallStatus.Unavailable);

    /// <summary>Gives furni to the inventory of a player. Works for a player who is offline too.</summary>
    Task<CallOutcome> GiveFurniAsync(int playerId, int definitionId, int amount, PluginGrantKey? key = null) => Unavailable;

    /// <summary>
    /// Deletes furni from the inventory of a player who is online, all or none. The value of an Ok outcome is false when the hotel
    /// refused, because a furni is not in the player's own inventory or is a chest with furni inside, or the player trades.
    /// </summary>
    Task<(CallOutcome Outcome, bool Deleted)> DeleteFurniAsync(int playerId, IReadOnlyList<uint> furniIds) => Task.FromResult<(CallOutcome, bool)>((CallStatus.Unavailable, false));

    /// <summary>Changes the look of a player who is online. <see cref="CallStatus.Invalid"/> when the hotel refuses the look.</summary>
    Task<CallOutcome> SetLookAsync(int playerId, string look, string gender) => Unavailable;

    Task<CallOutcome> SetMottoAsync(int playerId, string motto) => Unavailable;

    /// <summary>Adds an effect to the effects of a player who is online, as a purchase does.</summary>
    Task<CallOutcome> GiveEffectAsync(int playerId, int effectId, int seconds) => Unavailable;

    /// <summary>Shows an effect on the avatar of a player in its room, as the Wired effect does. 0 takes it off.</summary>
    Task<CallOutcome> ShowEffectAsync(int playerId, int effectId) => Unavailable;

    /// <summary>Takes a player out of the room the player is in, with the reason as an alert when there is one.</summary>
    Task<CallOutcome> KickAsync(int playerId, string reason) => Unavailable;

    /// <summary>Mutes a player, online or offline.</summary>
    Task<CallOutcome> MuteAsync(int playerId, int seconds) => Unavailable;

    /// <summary>Bans the account of a player, online or offline, through the hotel's ban service.</summary>
    Task<CallOutcome> BanAsync(string pluginId, int playerId, long seconds, string reason) => Unavailable;

    /// <summary>Shows a notification bubble to a player who is online. The image is a web address or empty.</summary>
    CallStatus Bubble(int playerId, string text, string image) => CallStatus.Unavailable;

    /// <summary>How many furni with this definition a player has in the inventory, online or offline.</summary>
    Task<(CallOutcome Outcome, int Count)> CountFurniAsync(int playerId, int definitionId) => Task.FromResult<(CallOutcome, int)>((CallStatus.Unavailable, 0));

    private static Task<CallOutcome> Unavailable => Task.FromResult<CallOutcome>(CallStatus.Unavailable);

    /// <summary>The public data of players, by id or by name. A player who does not exist has no entry.</summary>
    Task<IReadOnlyList<PlayerProfileRow>> ProfilesAsync(IReadOnlyList<int> ids, string name) => Task.FromResult<IReadOnlyList<PlayerProfileRow>>([]);

    /// <summary>The chat commands that a player who is online may use, sorted by name. A player who is not online has none.</summary>
    IReadOnlyList<CommandRow> CommandsOf(int playerId) => [];

    /// <summary>The catalogue pages that are switched on or visible, in the order of their ids, and the number of the one load that they all come from.</summary>
    (int Revision, CatalogPageData[] Pages) CatalogPages() => throw new HotelPartMissingException("catalogue");

    /// <summary>The number of the current load of the catalogue.</summary>
    int CatalogRevision() => throw new HotelPartMissingException("catalogue");

    /// <summary>A text after the word filter of the hotel, and after the one of the room when that room is loaded. A room id of 0 is no room.</summary>
    (string Text, bool HasBannedWord) FilterText(string text, int roomId) => throw new HotelPartMissingException("word filter");

    /// <summary>A text as each of these players sees it, only for the players who are online and hide a word of it with their own word filter.</summary>
    IReadOnlyList<(int PlayerId, string Text)> HideFor(string text, IReadOnlyList<int> playerIds) => throw new HotelPartMissingException("word filter");

    /// <summary>True when the other player is on the friend list of a player who is online. False for a player who is not online.</summary>
    bool IsFriend(int playerId, int otherId) => false;

    /// <summary>Shows the friend list of a player who is online in these categories until the player logs out. The plugin manager checked the rows.</summary>
    CallOutcome ShowFriendCategories(int playerId, IReadOnlyList<FriendCategoryRow> categories, IReadOnlyList<FriendPlacement> friends) => CallStatus.NotFound;

    /// <summary>Makes the plugin's own permission keys known to the hotel, so the owner can give them to ranks.</summary>
    void RegisterKeys(string pluginId, IReadOnlyList<(string Key, string Description)> keys) { }

    /// <summary>Which of these keys a player has, and the number of each number key that the player's ranks set. A player who is not online has none.</summary>
    PlayerRightsRow RightsOf(int playerId, IReadOnlyList<string> keys, IReadOnlyList<string> numberKeys) => new(playerId, [], []);

    /// <summary>Raised with the player id when the rights of a player who is online changed.</summary>
    event Action<int>? RightsChanged
    {
        add { }
        remove { }
    }

    /// <summary>Writes down what a plugin gave, took or did to a player, so the owner can see which plugin did what.</summary>
    void Audit(string pluginId, string text) { }

    /// <summary>Sends a named message to the client of a player. False when the player is not online.</summary>
    bool SendToClient(int playerId, string name, int request, ReadOnlyMemory<byte> body) => false;

    /// <summary>The tables of plugins, or null in a hotel that gives plugins no storage.</summary>
    IPluginStorage? Storage => null;

    /// <summary>The kept Wired boxes of plugins, or null in a hotel that takes no Wired boxes from plugins.</summary>
    PluginRegistrations? Registrations => null;

    /// <summary>Plugin boxes with these names are new. Furni with these interaction names become Wired boxes, also in loaded rooms.</summary>
    void WiredBoxesAdded(IReadOnlyCollection<string> names) { }

    /// <summary>Fires a plugin trigger in a loaded room. The avatar and the furni are 0 or must be in the room.</summary>
    CallStatus FireWiredTrigger(int roomId, string name, int avatar, int furni, int key) => CallStatus.Unavailable;

    /// <summary>Plugin furni interactions or balls with these names are new. Furni of a new ball become balls, also in loaded rooms.</summary>
    void FurniAdded(IReadOnlyCollection<string> names) { }

    /// <summary>
    /// Adds the furniture row of a plugin when the hotel has no furni with its item name. A row of the hotel is never changed.
    /// The value of an accepted outcome is "added" or "exists".
    /// </summary>
    RegistrationOutcome AddFurniRow(string pluginId, FurniRowSpec row) => new(false, "This hotel takes no furniture rows from plugins.", "");

    // Rooms API of plugins. A room or player that does not exist answers not found.

    /// <summary>A room, loaded or not. Null when it does not exist.</summary>
    Task<RoomRow?> FindRoomAsync(int roomId) => Task.FromResult<RoomRow?>(null);

    /// <summary>A loaded room as data, read in one pass of the room. Null when the room is not loaded.</summary>
    Task<RoomSnapshotRow?> SnapshotRoomAsync(int roomId) => Task.FromResult<RoomSnapshotRow?>(null);

    /// <summary>Places furni from the inventory of a player who is in the room, one furni per pass of the room. Plugin hooks are not asked.</summary>
    Task<(CallOutcome Outcome, BatchAnswer Answer)> PlaceFurniAsync(FurniPlaceBatch batch) => Task.FromResult<(CallOutcome, BatchAnswer)>((CallStatus.Unavailable, default));

    Task<(CallOutcome Outcome, BatchAnswer Answer)> MoveFurniAsync(FurniMoveBatch batch) => Task.FromResult<(CallOutcome, BatchAnswer)>((CallStatus.Unavailable, default));

    Task<(CallOutcome Outcome, BatchAnswer Answer)> PickUpFurniAsync(FurniPickUpBatch batch) => Task.FromResult<(CallOutcome, BatchAnswer)>((CallStatus.Unavailable, default));

    Task<(CallOutcome Outcome, int RoomId)> CreateRoomAsync(RoomCreation creation) => Task.FromResult<(CallOutcome, int)>((CallStatus.Unavailable, 0));

    /// <param name="keepValuables">True when the owner lets a copy keep furni that can be exchanged for currency and limited furni.</param>
    Task<(CallOutcome Outcome, RoomCopyAnswer Answer)> CopyRoomAsync(RoomCopyRequest request, bool keepValuables) => Task.FromResult<(CallOutcome, RoomCopyAnswer)>((CallStatus.Unavailable, default));

    Task<CallOutcome> SetRoomOwnerAsync(RoomOwnerChange change) => Unavailable;

    /// <summary>Sends a player who is online to a room, as a staff summon does.</summary>
    Task<CallOutcome> SendPlayerAsync(PlayerSend send) => Unavailable;

    /// <summary>A furniture definition by id, or by item name when the id is 0. Null when there is none.</summary>
    Task<FurniDefinitionSnapshot?> FurniDefinitionAsync(int id, string itemName) => Task.FromResult<FurniDefinitionSnapshot?>(null);

    /// <summary>Adds avatars without an account for a plugin. The values are checked already.</summary>
    Task<(CallOutcome Outcome, int[] Ids)> AddTemporaryAvatarsAsync(string pluginId, TemporaryAvatarAdd add) => Task.FromResult<(CallOutcome, int[])>((CallStatus.Unavailable, []));

    /// <summary>Removes avatars of a plugin from a room. An empty list removes all of them.</summary>
    Task<(CallOutcome Outcome, int Count)> RemoveTemporaryAvatarsAsync(string pluginId, int roomId, int[] ids) => Task.FromResult<(CallOutcome, int)>((CallStatus.Unavailable, 0));

    Task<(CallOutcome Outcome, BatchAnswer Answer)> OrderTemporaryAvatarsAsync(string pluginId, TemporaryAvatarOrderBatch batch) =>
        Task.FromResult<(CallOutcome, BatchAnswer)>((CallStatus.Unavailable, default));

    /// <summary>Removes the avatars of a plugin from every room, after its process is gone.</summary>
    Task RemoveAllTemporaryAvatarsAsync(string pluginId) => Task.CompletedTask;
}

/// <summary>A plugin asked for a part that this hotel does not have. The plugin gets the text.</summary>
internal sealed class HotelPartMissingException(string part) : Exception($"This hotel has no {part}.");

/// <summary>A catalogue page as plugins read it. The texts are in the order of their slots.</summary>
internal readonly record struct CatalogPageData(int Id, int ParentId, string Caption, string[] Texts, string RequiredPermission = "", bool IsSwitchedOn = true, int RequiredClubLevel = 0);

internal interface IPluginChild : IDisposable
{
    /// <summary>Bytes that the plugin process sends.</summary>
    Stream FromChild { get; }

    /// <summary>Bytes for the plugin process.</summary>
    Stream ToChild { get; }

    int ProcessId { get; }
    bool HasExited { get; }

    /// <summary>Completes when the process has ended. Null when the child cannot tell, so the caller looks at <see cref="HasExited"/>.</summary>
    Task? WhenExited => null;

    /// <summary>The lines for questions to the process. Null when it has none, and questions then go with the other messages.</summary>
    HookLines? HookLines => null;

    /// <summary>The memory the process uses right now, in bytes. 0 when it is not known.</summary>
    long MemoryBytes { get; }

    /// <summary>A line that the process wrote to its console.</summary>
    event Action<string>? Output
    {
        add { }
        remove { }
    }

    /// <summary>Raised when the process has ended, for any reason.</summary>
    event Action? Exited
    {
        add { }
        remove { }
    }

    void Kill();
}

internal interface IPluginProcessLauncher
{
    IPluginChild Start(string group, int memoryLimitMb, PluginOptions options);
}
