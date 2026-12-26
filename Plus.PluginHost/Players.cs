using System.Collections.Concurrent;
using Plus.Plugin;
using Plus.Plugin.Protocol;

namespace Plus.PluginHost;

/// <summary>What the plugin process knows about one player. The emulator keeps it up to date with events.</summary>
internal sealed class PlayerState(int id)
{
    public int Id { get; } = id;
    public volatile string Name = "";
    public volatile string Look = "";
    public volatile string Gender = "";
    public volatile string Motto = "";
    public volatile int RoomId;
    public volatile bool IsOnline;
    public volatile bool IsIdle;

    /// <summary>The player object that plugin code gets for this player. It is made once, so there is one object per player and session.</summary>
    public object? Wrapper;

    public static PlayerState From(in PlayerSnapshot snapshot, bool online)
    {
        var state = new PlayerState(snapshot.Id) { IsOnline = online };
        state.Take(snapshot);

        return state;
    }

    public void Take(in PlayerSnapshot snapshot)
    {
        Name = snapshot.Name;
        Look = snapshot.Look;
        Gender = snapshot.Gender;
        Motto = snapshot.Motto;
        RoomId = snapshot.RoomId;
    }
}

/// <summary>
/// The players who are online, as one plugin knows them. Each plugin has its own list and changes it on its queue,
/// in the order of the events. So in a handler a player is as they were when that event happened, also when more has happened since.
/// </summary>
internal sealed class PlayerDirectory
{
    private readonly ConcurrentDictionary<int, PlayerState> _online = new();
    private ulong _listVersion;
    private Dictionary<int, PlayerState> _gone = [];

    /// <summary>
    /// The newest state updates for players whose login this plugin has not had yet. A plugin that waits for the rows of a player
    /// gets the login later than the updates that every plugin process gets at once.
    /// </summary>
    private readonly Dictionary<int, Early> _early = [];

    public IEnumerable<PlayerState> Online => _online.Values;

    public PlayerState? Find(int id) => _online.GetValueOrDefault(id);

    /// <summary>The player of an event or a question. A player this plugin does not know has only an id.</summary>
    public PlayerState Of(int id) => _online.GetValueOrDefault(id) ?? _gone.GetValueOrDefault(id) ?? new PlayerState(id);

    /// <summary>Players who logged out while the plugin was down. Late events about them still show who they were, until the next full list.</summary>
    public void Remember(PlayerSnapshot[] gone)
    {
        var remembered = new Dictionary<int, PlayerState>();

        // A player can log out more than once in that time. The last logout shows the player as they were last.
        foreach (var player in gone) {
            remembered[player.Id] = PlayerState.From(player with { RoomId = 0 }, online: false);
        }

        _gone = remembered;
    }

    /// <summary>
    /// Takes a new full list and returns the ids of the players who are gone.
    /// A player who is still online stays the same object, so what plugin code holds stays right.
    /// </summary>
    /// <param name="idle">The players whose avatar is idle.</param>
    public IReadOnlyList<int> Replace(PlayerSnapshot[] players, ulong version = 0, IReadOnlyCollection<int>? idle = null)
    {
        _listVersion = version;
        _gone = [];
        _early.Clear();
        var listed = new HashSet<int>();

        foreach (var player in players) {
            listed.Add(player.Id);

            if (!_online.TryGetValue(player.Id, out var known)) {
                known = _online[player.Id] = PlayerState.From(player, online: true);
            }

            known.Take(player);
            known.IsIdle = idle?.Contains(player.Id) == true;
        }

        var gone = new List<int>();

        foreach (var id in _online.Keys) {
            if (!listed.Contains(id) && _online.TryRemove(id, out var left)) {
                left.IsOnline = false;
                left.RoomId = 0;
                gone.Add(id);
            }
        }

        return gone;
    }

    /// <summary>
    /// Takes in what an event says about a player and returns that player.
    /// An event that the last full list already includes changes nothing: it arrived late, for example after a restart.
    /// </summary>
    public PlayerState? Apply(PluginEventType type, ReadOnlySpan<byte> body, ulong version = 0)
    {
        var included = version != 0 && version <= _listVersion;

        switch (type) {
            case PluginEventType.PlayerResumed:
            case PluginEventType.PlayerLoggedIn:
                var login = WireCodec.Decode<PlayerSnapshot>(body);

                if (included) {
                    return Find(login.Id) ?? PlayerState.From(login, online: true);
                }

                var known = _online.GetOrAdd(login.Id, _ => PlayerState.From(login, online: true));

                if (_early.Remove(login.Id, out var early)) {
                    early.ApplyTo(known, version);
                }

                return known;
            case PluginEventType.PlayerLoggedOut:
                var logout = WireCodec.Decode<PlayerSnapshot>(body);
                _early.Remove(logout.Id);

                if (included) {
                    return PlayerState.From(logout with { RoomId = 0 }, online: false);
                }

                if (!_online.TryRemove(logout.Id, out var gone)) {
                    gone = PlayerState.From(logout, online: false);
                }

                gone.IsOnline = false;
                gone.RoomId = 0;
                gone.IsIdle = false;

                return gone;
            case PluginEventType.PlayerEnteredRoom:
                var entry = WireCodec.Decode<PlayerRoomEntry>(body);

                if (!included && Find(entry.PlayerId) is { } entering) {
                    entering.RoomId = entry.RoomId;
                    entering.IsIdle = false;
                }

                return Find(entry.PlayerId);
            case PluginEventType.PlayerLeftRoom:
                var exit = WireCodec.Decode<PlayerRoomExit>(body);

                if (!included && Find(exit.PlayerId) is { } leaving && leaving.RoomId == exit.RoomId) {
                    leaving.RoomId = 0;
                    leaving.IsIdle = false;
                }

                return Find(exit.PlayerId);
            case PluginEventType.PlayerIdleChanged:
                var idle = WireCodec.Decode<PlayerIdle>(body);

                if (!included && Find(idle.PlayerId) is { } resting) {
                    resting.IsIdle = idle.Idle;
                }
                else if (!included && version != 0) {
                    EarlyOf(idle.PlayerId).Idle = (idle.Idle, version);
                }

                return Find(idle.PlayerId);
            case PluginEventType.PlayerChanged:
                var change = WireCodec.Decode<PlayerChange>(body);

                if (!included && Find(change.PlayerId) is { } changed) {
                    Early.Take(changed, change);
                }
                else if (!included && version != 0) {
                    EarlyOf(change.PlayerId).Change = (change, version);
                }

                return Find(change.PlayerId);
            default:
                return null;
        }
    }

    private Early EarlyOf(int playerId) => _early.TryGetValue(playerId, out var early) ? early : _early[playerId] = new();

    /// <summary>State updates with their numbers. Updates come in order, so the last one is the newest.</summary>
    private sealed class Early
    {
        public (PlayerChange Value, ulong Version)? Change;
        public (bool Value, ulong Version)? Idle;

        /// <summary>Applies what is newer than the login.</summary>
        public void ApplyTo(PlayerState player, ulong login)
        {
            if (Change is { } change && change.Version > login) {
                Take(player, change.Value);
            }

            if (Idle is { } idle && idle.Version > login) {
                player.IsIdle = idle.Value;
            }
        }

        public static void Take(PlayerState player, in PlayerChange change)
        {
            player.Name = change.Name;
            player.Look = change.Look;
            player.Gender = change.Gender;
            player.Motto = change.Motto;
        }
    }
}

/// <summary>
/// Which of the plugin's declared permission keys each online player has. The emulator sends them before the login event
/// and again when they change, so a read needs no call and a hook may use it.
/// </summary>
internal sealed class PlayerRightsStore
{
    private readonly ConcurrentDictionary<int, Held> _players = new();
    private HashSet<string> _declared = [];
    private long _arrivals;

    /// <summary>True when the plugin reads at least one key. The emulator then sends it every login with its own number.</summary>
    public bool Any => _declared.Count > 0;

    public void Declare(IEnumerable<string> keys) => _declared = keys.ToHashSet(StringComparer.Ordinal);

    public void Take(PlayerRightsRow[] rows)
    {
        var arrival = Interlocked.Increment(ref _arrivals);

        foreach (var row in rows) {
            _players[row.PlayerId] = new(row.Keys.ToHashSet(StringComparer.Ordinal), row.Numbers.ToDictionary(number => number.Key, number => number.Value, StringComparer.Ordinal), arrival);
        }
    }

    /// <summary>
    /// A number that goes up with every message of rights. Rights are taken in when their message arrives, but a list of players
    /// or a logout is handled later, on the queue of the plugin. So each of those notes this number when it arrives.
    /// </summary>
    public long Now => Interlocked.Read(ref _arrivals);

    /// <summary>Forgets the rights of a player who logged out, unless they arrived after the logout did.</summary>
    public void Forget(int playerId, long asOf)
    {
        if (_players.TryGetValue(playerId, out var held) && held.Arrival <= asOf) {
            _players.TryRemove(new KeyValuePair<int, Held>(playerId, held));
        }
    }

    /// <summary>Forgets the players who are not in a full list, unless their rights arrived after the list did.</summary>
    public void Keep(IEnumerable<int> online, long asOf)
    {
        var listed = online.ToHashSet();

        foreach (var (id, held) in _players) {
            if (!listed.Contains(id) && held.Arrival <= asOf) {
                _players.TryRemove(new KeyValuePair<int, Held>(id, held));
            }
        }
    }

    public bool Has(int playerId, string key)
    {
        var declared = Declared(key);

        return _players.TryGetValue(playerId, out var rights) && rights.Keys.Contains(declared);
    }

    public int Number(int playerId, string key, int fallback)
    {
        var declared = Declared(key);

        return _players.TryGetValue(playerId, out var rights) && rights.Numbers.TryGetValue(declared, out var number) ? number : fallback;
    }

    private sealed record Held(HashSet<string> Keys, Dictionary<string, int> Numbers, long Arrival);

    private string Declared(string key) => _declared.Contains(key)
        ? key
        : throw new InvalidOperationException($"The plugin did not declare the permission key '{key}'. Add [PermissionKey] to a const string field with the value \"{key}\", so the plugin gets it for every player.");
}

/// <summary>A player as one plugin sees them. Calls made through it belong to that plugin.</summary>
internal sealed class PluginPlayer(PluginInstance plugin, PlayerState state) : IPlayer
{
    internal const string NotYet = "This part of the plugin SDK is not available in this emulator version.";

    public PlayerId Id => new(state.Id);
    public string Name => state.Name;
    public string Look => state.Look;
    public string Gender => state.Gender;
    public string Motto => state.Motto;
    public RoomId? RoomId => state.RoomId == 0 ? null : new(state.RoomId);
    public AvatarId? Avatar => throw new NotSupportedException(NotYet);
    public bool IsIdle => state.IsIdle;
    public bool IsOnline => state.IsOnline;

    public TData Data<TData>() where TData : class, new() => plugin.PlayerData.Get<TData>(state.Id);

    public bool Has(string permissionKey) => plugin.Rights.Has(state.Id, permissionKey);

    public int Number(string permissionKey, int fallback) => plugin.Rights.Number(state.Id, permissionKey, fallback);

    public async ValueTask<IReadOnlyList<CommandInfo>> CommandsAsync()
    {
        var answer = WireCodec.Decode<CommandList>(await plugin.CallAsync(CallKind.PlayerCommands, WireCodec.Encode(new CommandsQuery(state.Id))));

        return answer.Commands.Select(row => new CommandInfo(row.Name, row.Usage, row.Description)).ToArray();
    }

    public async ValueTask<bool> IsFriendAsync(PlayerId other) =>
        WireCodec.Decode<FriendAnswer>(await plugin.CallAsync(CallKind.PlayerIsFriend, WireCodec.Encode(new FriendQuery(state.Id, other.Value)))).IsFriend;

    public async ValueTask ShowFriendCategoriesAsync(FriendCategories categories)
    {
        ArgumentNullException.ThrowIfNull(categories);

        var list = new FriendCategoryList(state.Id,
            [.. categories.Categories.Select(category => new FriendCategoryRow(category.Id, category.Name ?? ""))],
            [.. categories.Friends.Select(friend => new FriendPlacement(friend.Key.Value, friend.Value))]);

        await plugin.CallAsync(CallKind.PlayerFriendCategories, WireCodec.Encode(list));
    }

    public async ValueTask WhisperAsync(string text) => await plugin.CallAsync(CallKind.PlayerWhisper, WireCodec.Encode(new PlayerText(state.Id, text)));

    public async ValueTask AlertAsync(string text) => await plugin.CallAsync(CallKind.PlayerAlert, WireCodec.Encode(new PlayerText(state.Id, text)));

    public async ValueTask BubbleAsync(string text, string image = "") =>
        await plugin.CallAsync(CallKind.PlayerBubble, WireCodec.Encode(new BubbleText(state.Id, text ?? "", image ?? "")));
}

/// <summary>The calls of one plugin that give, take or change something of a player.</summary>
internal sealed class HostPlayerActions(PluginInstance plugin) : IPlayerActions
{
    public ValueTask<GrantResult> GiveCurrencyAsync(PlayerId playerId, Currency currency, int amount, OnceKey once) => CurrencyAsync(playerId, currency, amount, once, give: true);

    public ValueTask<GrantResult> TakeCurrencyAsync(PlayerId playerId, Currency currency, int amount, OnceKey once) => CurrencyAsync(playerId, currency, amount, once, give: false);

    private async ValueTask<GrantResult> CurrencyAsync(PlayerId playerId, Currency currency, int amount, OnceKey once, bool give)
    {
        if (amount <= 0) {
            throw new PluginCallException(CallError.Invalid, "The amount must be above zero.");
        }

        return Result(await plugin.CallAsync(CallKind.PlayerCurrency, WireCodec.Encode(new CurrencyChange(playerId.Value, currency.Type, give ? amount : -amount, once.Value ?? "", once.KeepForever))));
    }

    private async ValueTask<GrantResult> BadgeAsync(PlayerId playerId, string badge, OnceKey once, bool take) =>
        Result(await plugin.CallAsync(CallKind.PlayerBadge, WireCodec.Encode(new BadgeChange(playerId.Value, badge ?? "", take, once.Value ?? "", once.KeepForever))));

    /// <summary>The emulator answers with one byte: 1 when it did the thing now, 0 when the key was used before.</summary>
    private static GrantResult Result(byte[] answer) => answer is [1] ? GrantResult.Done : GrantResult.AlreadyDone;

    public async ValueTask<GrantResult> GiveFurniAsync(PlayerId playerId, int furniDefinitionId, int amount, OnceKey once) =>
        Result(await plugin.CallAsync(CallKind.PlayerFurni, WireCodec.Encode(new FurniGift(playerId.Value, furniDefinitionId, amount, once.Value ?? "", once.KeepForever))));

    /// <summary>The emulator answers with one byte: 1 when it deleted the furni, 0 when it refused.</summary>
    public async ValueTask<bool> DeleteFurniAsync(PlayerId playerId, IReadOnlyCollection<FurniId> furni) =>
        await plugin.CallAsync(CallKind.PlayerFurniDelete, WireCodec.Encode(new FurniDelete(playerId.Value, furni.Select(id => id.Value).ToArray()))) is [1];

    public ValueTask<GrantResult> GiveBadgeAsync(PlayerId playerId, string badge, OnceKey once) => BadgeAsync(playerId, badge, once, take: false);

    public ValueTask<GrantResult> TakeBadgeAsync(PlayerId playerId, string badge, OnceKey once) => BadgeAsync(playerId, badge, once, take: true);

    /// <summary>The emulator answers with one byte: 1 when it took the look, 0 when it refused it.</summary>
    public async ValueTask<bool> SetLookAsync(PlayerId playerId, string look, string gender) =>
        await plugin.CallAsync(CallKind.PlayerLook, WireCodec.Encode(new LookChange(playerId.Value, look ?? "", gender ?? ""))) is [1];

    public async ValueTask SetMottoAsync(PlayerId playerId, string motto) => await plugin.CallAsync(CallKind.PlayerMotto, WireCodec.Encode(new PlayerText(playerId.Value, motto ?? "")));

    public async ValueTask GiveEffectAsync(PlayerId playerId, int effectId, TimeSpan duration) =>
        await plugin.CallAsync(CallKind.PlayerEffect, WireCodec.Encode(new EffectGift(playerId.Value, effectId, Seconds(duration))));

    public async ValueTask ShowEffectAsync(PlayerId playerId, int effectId) =>
        await plugin.CallAsync(CallKind.PlayerShowEffect, WireCodec.Encode(new EffectShow(playerId.Value, effectId)));

    public async ValueTask KickAsync(PlayerId playerId, string reason = "") => await plugin.CallAsync(CallKind.PlayerKick, WireCodec.Encode(new PlayerText(playerId.Value, reason ?? "")));

    public async ValueTask MuteAsync(PlayerId playerId, TimeSpan duration) =>
        await plugin.CallAsync(CallKind.PlayerMute, WireCodec.Encode(new Sanction(playerId.Value, Seconds(duration), "")));

    public async ValueTask BanAsync(PlayerId playerId, TimeSpan duration, string reason) =>
        await plugin.CallAsync(CallKind.PlayerBan, WireCodec.Encode(new Sanction(playerId.Value, Seconds(duration), reason ?? "")));

    /// <summary>Whole seconds, rounded up. The emulator checks the range.</summary>
    private static long Seconds(TimeSpan duration) => (long)Math.Ceiling(duration.TotalSeconds);
}

internal sealed class HostPlayers(PluginInstance plugin) : IPlayers
{
    public IReadOnlyCollection<IPlayer> Online => plugin.Players.Online.Select(plugin.Player).ToList();

    public IPlayerActions Actions { get; } = new HostPlayerActions(plugin);

    public IPlayer? Find(PlayerId playerId) => plugin.Players.Find(playerId.Value) is { } state ? plugin.Player(state) : null;

    public IPlayer? Find(string name) =>
        plugin.Players.Online.FirstOrDefault(player => string.Equals(player.Name, name, StringComparison.OrdinalIgnoreCase)) is { } state ? plugin.Player(state) : null;

    public async ValueTask<PlayerProfile?> ProfileAsync(PlayerId playerId) => (await AskAsync([playerId.Value], "")).FirstOrDefault();

    public async ValueTask<PlayerProfile?> ProfileAsync(string name) => string.IsNullOrEmpty(name) ? null : (await AskAsync([], name)).FirstOrDefault();

    public async ValueTask<IReadOnlyDictionary<PlayerId, PlayerProfile>> ProfilesAsync(IReadOnlyCollection<PlayerId> players) =>
        (await AskAsync(players.Select(player => player.Value).Distinct().ToArray(), "")).ToDictionary(profile => profile.Id);

    private async ValueTask<List<PlayerProfile>> AskAsync(int[] ids, string name)
    {
        var answer = WireCodec.Decode<ProfileList>(await plugin.CallAsync(CallKind.PlayerProfiles, WireCodec.Encode(new ProfileQuery(ids, name))));

        return answer.Players.Select(row => new PlayerProfile(new(row.Player.Id), row.Player.Name, row.Player.Look, row.Player.Gender, row.Player.Motto, row.Online)).ToList();
    }

    public async ValueTask<int> CountFurniAsync(PlayerId player, int definitionId) =>
        WireCodec.Decode<FurniCount>(await plugin.CallAsync(CallKind.PlayerFurniCount, WireCodec.Encode(new FurniCountQuery(player.Value, definitionId)))).Count;
}
