namespace Plus.Plugin;

/// <summary>A player who is online. The values are kept up to date by the SDK.</summary>
public interface IPlayer
{
    PlayerId Id { get; }
    string Name { get; }
    string Look { get; }
    string Gender { get; }
    string Motto { get; }

    /// <summary>The room the player is in, or null.</summary>
    RoomId? RoomId { get; }

    /// <summary>Not available yet: it always throws <see cref="NotSupportedException"/>.</summary>
    [Obsolete("Not available yet, it always throws. Take the avatar id from PlayerStepped.Avatar or from the Avatars of a room snapshot.")]
    AvatarId? Avatar { get; }

    bool IsIdle { get; }

    /// <summary>False after the player logged out.</summary>
    bool IsOnline { get; }

    /// <summary>
    /// The row of this player in a <see cref="PlayerDataAttribute"/> class. The SDK loads and saves it.
    /// The row is loaded before the plugin gets any event, hook or command for this player.
    /// </summary>
    TData Data<TData>() where TData : class, new();

    /// <summary>True when the player's rank has the permission key. It is a local read, so a hook may use it.</summary>
    bool Has(string permissionKey);

    /// <summary>The number that the player's rank has for a permission key, or the fallback. It is a local read, so a hook may use it.</summary>
    int Number(string permissionKey, int fallback);

    /// <summary>The chat commands that this player may use, sorted by name. It is the same list as the command <c>:commands</c> shows: the commands of the hotel and of every plugin. Empty when the player is offline.</summary>
    ValueTask<IReadOnlyList<CommandInfo>> CommandsAsync();

    /// <summary>True when the other player is on the friend list of this player. False when this player is offline.</summary>
    ValueTask<bool> IsFriendAsync(PlayerId other);

    /// <summary>
    /// Shows the friend list of this player in these categories, until the player logs out or the plugin shows others.
    /// The hotel sends them with the friend list, so the player sees them at once. It keeps nothing: show them again after each login.
    /// A friend id that is not a friend of the player is left out. Throws with <see cref="CallError.Invalid"/> for a category id below 1,
    /// two categories with one id, an empty or too long name, too many categories, or a friend in a category that is not in the list.
    /// </summary>
    ValueTask ShowFriendCategoriesAsync(FriendCategories categories);

    ValueTask WhisperAsync(string text);
    ValueTask AlertAsync(string text);

    /// <summary>Shows a notification bubble.</summary>
    ValueTask BubbleAsync(string text, string image = "");
}

/// <summary>Public data of a player who may be offline.</summary>
public sealed record PlayerProfile(PlayerId Id, string Name, string Look, string Gender, string Motto, bool IsOnline);

public interface IPlayers
{
    IReadOnlyCollection<IPlayer> Online { get; }

    IPlayer? Find(PlayerId playerId);
    IPlayer? Find(string name);

    ValueTask<PlayerProfile?> ProfileAsync(PlayerId playerId);
    ValueTask<PlayerProfile?> ProfileAsync(string name);

    /// <summary>Reads many profiles in one call. A player who does not exist has no entry.</summary>
    ValueTask<IReadOnlyDictionary<PlayerId, PlayerProfile>> ProfilesAsync(IReadOnlyCollection<PlayerId> players);

    /// <summary>Counts the furni with this definition in the inventory of a player.</summary>
    ValueTask<int> CountFurniAsync(PlayerId player, int definitionId);

    /// <summary>Calls that give, take or change something. Gifts and takes work for a player who is online or offline.</summary>
    IPlayerActions Actions { get; }
}

/// <summary>
/// A key that the emulator performs only once, such as <c>reward:42:level10</c>.
/// A second call with the same key answers <see cref="GrantResult.AlreadyDone"/> and changes nothing.
/// </summary>
public readonly record struct OnceKey(string Value, bool KeepForever = false)
{
    public static implicit operator OnceKey(string value) => new(value);

    /// <summary>A key for a reward that exists once per account. The emulator never forgets it.</summary>
    public static OnceKey Forever(string value) => new(value, true);
}

public enum GrantResult
{
    Done,
    AlreadyDone,
}

/// <summary>
/// A currency by the number that the client uses: -1 is credits, and every number from 0 up is an activity point type,
/// such as 0 for duckets, 5 for diamonds, 103 for GOTW points or the number of a seasonal currency. Any other number is refused.
/// </summary>
public readonly record struct Currency(int Type)
{
    public static readonly Currency Credits = new(-1);
    public static readonly Currency Duckets = new(0);
    public static readonly Currency Diamonds = new(5);
}

public interface IPlayerActions
{
    ValueTask<GrantResult> GiveCurrencyAsync(PlayerId playerId, Currency currency, int amount, OnceKey once);
    ValueTask<GrantResult> TakeCurrencyAsync(PlayerId playerId, Currency currency, int amount, OnceKey once);
    ValueTask<GrantResult> GiveFurniAsync(PlayerId playerId, int furniDefinitionId, int amount, OnceKey once);

    /// <summary>
    /// Deletes furni from the inventory of a player who is online, as when the player deletes them. One call deletes 1 to 500 different furni.
    /// It deletes all of them or none: false when one of them is not in the player's own inventory, for example because it is in a room,
    /// when one of them is a Wired chest with furni inside, or while the player trades. The inventory of the player shows the change at once.
    /// </summary>
    ValueTask<bool> DeleteFurniAsync(PlayerId playerId, IReadOnlyCollection<FurniId> furni);

    ValueTask<GrantResult> GiveBadgeAsync(PlayerId playerId, string badge, OnceKey once);
    ValueTask<GrantResult> TakeBadgeAsync(PlayerId playerId, string badge, OnceKey once);

    /// <summary>Changes the look. Returns false when the emulator refused it because the player does not own all of the clothes.</summary>
    ValueTask<bool> SetLookAsync(PlayerId playerId, string look, string gender);

    ValueTask SetMottoAsync(PlayerId playerId, string motto);
    ValueTask GiveEffectAsync(PlayerId playerId, int effectId, TimeSpan duration);

    /// <summary>
    /// Shows an effect on the avatar of the player in its room now, as the Wired effect does. The effect inventory does not change.
    /// 0 takes the effect off. The effect ends when the avatar leaves the room. The effect id is from 0 to 99,999.
    /// </summary>
    ValueTask ShowEffectAsync(PlayerId playerId, int effectId);
    ValueTask KickAsync(PlayerId playerId, string reason = "");
    ValueTask MuteAsync(PlayerId playerId, TimeSpan duration);
    ValueTask BanAsync(PlayerId playerId, TimeSpan duration, string reason);
}

/// <summary>Reads furniture definitions.</summary>
public interface IFurniDirectory
{
    ValueTask<FurniDefinition?> FindAsync(int definitionId);
    ValueTask<FurniDefinition?> FindAsync(string itemName);
}

/// <param name="ClientId">The id that the client uses for this furni.</param>
public sealed record FurniDefinition(int Id, string ItemName, string PublicName, FurniKind Kind, int ClientId, string InteractionName, int Width, int Length, double Height, bool CanStack, bool CanWalk, bool CanSit);

public enum FurniKind
{
    Floor,
    Wall,
}
