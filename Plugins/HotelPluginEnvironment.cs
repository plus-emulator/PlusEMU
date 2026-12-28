using System.Collections.Concurrent;
using System.Globalization;
using Microsoft.Extensions.Logging;
using Plus.Communication.Packets.Outgoing.Plugins;
using Plus.Core.Language;
using Plus.Communication.Packets.Outgoing.Rooms.Notifications;
using Plus.Core.Settings;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Moderation;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.Chat.Commands;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.Effects;
using Plus.HabboHotel.Users.Grants;
using Plus.HabboHotel.Users.Inventory.Furniture;
using Plus.Plugin.Protocol;
using Plus.Plugins.Storage;
using Plus.Utilities.DependencyInjection;

namespace Plus.Plugins;

/// <summary>Connects the plugin manager to the running hotel.</summary>
internal sealed partial class HotelPluginEnvironment : IPluginEnvironment
{
    private const string NotAvailable = "This command is not available right now.";
    private static readonly CallOutcome NotOnline = new(CallStatus.NotFound, "The player is not online.");

    private readonly ICommandManager _commands;
    private readonly IGameClientManager _clients;
    private readonly ISettingsManager _settings;
    private readonly ILanguageManager _texts;
    private readonly ILoggerFactory _loggers;
    private readonly GamePlugins? _game;
    private readonly IUserMaintenanceService? _maintenance;
    private readonly IUserGrantService? _grants;
    private readonly PluginProfileStore? _profiles;
    private readonly IAccessControl? _access;
    private readonly IUserProfileService? _looks;
    private readonly IModeratorActionService? _moderation;
    private readonly IModerationManager? _bans;
    private readonly IAvatarEffectService? _effects;
    private readonly IFurnitureInventoryLoader? _inventories;
    private readonly IModeratorUserLookup? _users;
    private readonly TimeProvider _clock;
    private readonly ConcurrentDictionary<string, ChatCommand> _added = new();
    private readonly ConcurrentDictionary<string, string> _settingValues = new();
    private readonly ConcurrentDictionary<string, string> _textValues = new();
    private readonly ConcurrentDictionary<string, ILogger> _logs = new();

    /// <summary>Held while a reload passes on changes, which writes missing rows, and while the rows of a plugin are deleted.</summary>
    private readonly Lock _values = new();

    public HotelPluginEnvironment(ICommandManager commands, IGameClientManager clients, ISettingsManager settings, ILanguageManager texts, ILoggerFactory loggers,
        GamePlugins? game = null, IPluginStorage? storage = null, IUserMaintenanceService? maintenance = null, IUserGrantService? grants = null,
        PluginProfileStore? profiles = null, IAccessControl? access = null, IUserProfileService? looks = null, IModeratorActionService? moderation = null,
        IModerationManager? bans = null, IAvatarEffectService? effects = null, IFurnitureInventoryLoader? inventories = null, IModeratorUserLookup? users = null, TimeProvider? clock = null)
    {
        _users = users;
        _looks = looks;
        _moderation = moderation;
        _bans = bans;
        _effects = effects;
        _inventories = inventories;
        _clock = clock ?? TimeProvider.System;
        _access = access;

        if (access != null) {
            access.AccessChanged += habbo => RightsChanged?.Invoke(habbo.Id);
        }

        _game = game;
        _maintenance = maintenance;
        _grants = grants;
        _profiles = profiles;
        Storage = storage;
        _commands = commands;
        _clients = clients;
        _settings = settings;
        _texts = texts;
        _loggers = loggers;
        settings.Reloaded += () =>
        {
            lock (_values) {
                PassOnChanges(_settingValues, settings.Ensure, SettingChanged);
            }
        };
        texts.Reloaded += () =>
        {
            lock (_values) {
                PassOnChanges(_textValues, texts.Ensure, TextChanged);
            }
        };
    }

    public IPluginStorage? Storage { get; }

    /// <summary>Runs a plugin command for a player. Returns false when the plugin does not take it right now.</summary>
    public Func<string, string, PlayerSnapshot, string[], bool> Execute { get; set; } = (_, _, _, _) => false;

    /// <summary>Raised with the key and the new value when the owner changed a setting of a plugin.</summary>
    public event Action<string, string>? SettingChanged;

    public event Action<string, string>? TextChanged;

    /// <summary>Raised with the player id when the rights of a player who is online changed.</summary>
    public event Action<int>? RightsChanged;

    public bool TryAddCommand(string pluginId, PluginCommand command, out string error)
    {
        error = "";

        if (_added.TryGetValue(command.Name, out var existing)) {
            if (existing.PluginId != pluginId) {
                error = $"The command '{command.Name}' belongs to the plugin '{existing.PluginId}'.";

                return false;
            }

            existing.Command = command;

            return true;
        }

        var added = new ChatCommand(this, pluginId, command);

        if (!_commands.TryRegister(added)) {
            error = $"The command '{command.Name}' already exists.";

            return false;
        }

        _added[command.Name] = added;

        return true;
    }

    public void RemoveCommand(string pluginId, string name)
    {
        if (_added.TryGetValue(name, out var added) && added.PluginId == pluginId && _added.TryRemove(name, out _)) {
            _commands.Unregister(added);
        }
    }

    public string EnsureSetting(string key, string defaultValue) => _settingValues[key] = _settings.Ensure(StoredKey(key), defaultValue);

    public string EnsureText(string key, string defaultValue) => _textValues[key] = _texts.Ensure(StoredKey(key), defaultValue);

    public void ForgetValues(string pluginId, Func<IReadOnlyCollection<string>> delete)
    {
        lock (_values) {
            foreach (var known in new[] { _settingValues, _textValues }) {
                foreach (var key in known.Keys.Where(key => key.StartsWith(pluginId + ".", StringComparison.Ordinal))) {
                    known.TryRemove(key, out _);
                }
            }

            var gone = delete();
            _settings.Forget(gone);
            _texts.Forget(gone);
        }
    }

    // Plugin values have their own part of the hotel's tables, so a plugin id can never match a key of the hotel.
    private static string StoredKey(string key) => "plugin." + key;

    public CallStatus Whisper(int playerId, string text) => Send(playerId, client => client.SendWhisper(text));

    public CallStatus Alert(int playerId, string text) => Send(playerId, client => client.SendNotification(text));

    public void Log(string pluginId, PluginLogLevel level, string message) =>
        _logs.GetOrAdd(pluginId, id => _loggers.CreateLogger("Plugin." + id)).Log(level switch
        {
            PluginLogLevel.Debug => LogLevel.Debug,
            PluginLogLevel.Warning => LogLevel.Warning,
            PluginLogLevel.Error => LogLevel.Error,
            _ => LogLevel.Information,
        }, "{Message}", message);

    public async Task<CallOutcome> ChangeCurrencyAsync(int playerId, int type, int amount, PluginGrantKey? key = null)
    {
        if (_maintenance == null) {
            return CallStatus.Unavailable;
        }

        if (UserCurrency.From(type) == null) {
            return new(CallStatus.Invalid, $"This hotel has no currency with the number {type}.");
        }

        return Outcome(amount > 0 ? await _maintenance.GiveCurrency(playerId, type, amount, key) : await _maintenance.TakeCurrency(playerId, type, -amount, key));
    }

    public async Task<CallOutcome> ChangeBadgeAsync(int playerId, string badge, bool take, PluginGrantKey? key = null)
    {
        if (_grants == null) {
            return CallStatus.Unavailable;
        }

        if (!take) {
            return Outcome(await _grants.GiveBadge(playerId, badge, key));
        }

        // The take of RCON refuses a player who is online. A plugin takes the badge from the session too.
        var taken = await _grants.TakeBadge(playerId, badge, key);

        return Outcome(taken.Code == GrantOutcome.UserOnline ? await _grants.TakeBadgeFromSession(playerId, badge, key) : taken);
    }

    private static CallOutcome Outcome(GrantOutcome outcome) => outcome.Code switch
    {
        _ when outcome.Succeeded => CallStatus.Ok,
        GrantOutcome.UserNotFound => CallStatus.NotFound,
        GrantOutcome.InsufficientBalance => new CallOutcome(CallStatus.Invalid, "The player does not have enough of this currency."),
        GrantOutcome.BalanceOverflow => new CallOutcome(CallStatus.Invalid, "The player cannot hold that much of this currency."),
        GrantOutcome.UnknownBadge or GrantOutcome.RestrictedBadge => new CallOutcome(CallStatus.Invalid, "The hotel does not give this badge."),
        GrantOutcome.UnknownFurniture => new CallOutcome(CallStatus.Invalid, "The hotel has no furni with this definition id."),
        GrantOutcome.FurnitureNotGrantable => new CallOutcome(CallStatus.Invalid, "The hotel does not give this furni."),
        GrantOutcome.InvalidPayload or GrantOutcome.TooLarge => CallStatus.Invalid,
        GrantOutcome.Busy => CallStatus.Unavailable,
        _ => CallStatus.Failed,
    };

    public async Task<CallOutcome> GiveFurniAsync(int playerId, int definitionId, int amount, PluginGrantKey? key = null) =>
        _grants == null ? CallStatus.Unavailable : playerId <= 0 ? CallStatus.NotFound : Outcome(await _grants.GiveFurni(playerId, (uint)definitionId, amount, key: key));

    public Task<(CallOutcome Outcome, bool Deleted)> DeleteFurniAsync(int playerId, IReadOnlyList<uint> furniIds)
    {
        if (InventoryDelete == null) {
            return Task.FromResult<(CallOutcome, bool)>((CallStatus.Unavailable, false));
        }

        if (_clients.GetClientByUserId(playerId) is not { } client || client.GetHabbo() == null) {
            return Task.FromResult<(CallOutcome, bool)>((NotOnline, false));
        }

        return Task.FromResult<(CallOutcome, bool)>((CallStatus.Ok, InventoryDelete.TryDelete(client, furniIds)));
    }

    public Task<CallOutcome> SetLookAsync(int playerId, string look, string gender) => OnlineAsync(_looks, playerId,
        async (looks, client) => await looks.SetLook(client, look, gender) ? CallStatus.Ok : new CallOutcome(CallStatus.Invalid, "The hotel refused the look."));

    public Task<CallOutcome> SetMottoAsync(int playerId, string motto) => OnlineAsync(_looks, playerId, async (looks, client) =>
    {
        await looks.SetMotto(client, motto);

        return CallStatus.Ok;
    });

    public Task<CallOutcome> GiveEffectAsync(int playerId, int effectId, int seconds) => OnlineAsync(_effects, playerId,
        (effects, client) => Task.FromResult(effects.Give(client, effectId, seconds) ? CallStatus.Ok : new CallOutcome(CallStatus.Unavailable, "The effects of the player are not loaded yet.")));

    public Task<CallOutcome> ShowEffectAsync(int playerId, int effectId)
    {
        if (_clients.GetClientByUserId(playerId)?.GetHabbo() is not { } habbo) {
            return Task.FromResult(NotOnline);
        }

        if (habbo.Effects == null) {
            return Task.FromResult(new CallOutcome(CallStatus.Unavailable, "The effects of the player are not loaded yet."));
        }

        var shown = false;

        if (habbo.CurrentRoom is { } room) {
            room.RunOutsidePass(() =>
            {
                if (room.GetRoomUserManager().GetRoomUserByHabbo(habbo.Id) is { } avatar) {
                    avatar.ApplyEffect(effectId);
                    // The room takes back an effect it gave when the avatar leaves.
                    avatar.RoomEffect = effectId;
                    shown = true;
                }
            });
        }

        return Task.FromResult(shown ? CallStatus.Ok : new CallOutcome(CallStatus.Invalid, "The player is not in a room."));
    }

    public Task<CallOutcome> KickAsync(int playerId, string reason) => OnlineAsync(_moderation, playerId,
        (moderation, _) => Task.FromResult(moderation.Kick(playerId, reason) ? CallStatus.Ok : new CallOutcome(CallStatus.Invalid, "The player is not in a room.")));

    public Task<CallOutcome> MuteAsync(int playerId, int seconds)
    {
        if (_moderation == null || _users == null) {
            return Task.FromResult<CallOutcome>(CallStatus.Unavailable);
        }

        if (_users.GetUsername(playerId) == null) {
            return Task.FromResult<CallOutcome>(CallStatus.NotFound);
        }

        _moderation.Mute(playerId, seconds);

        return Task.FromResult<CallOutcome>(CallStatus.Ok);
    }

    public async Task<CallOutcome> BanAsync(string pluginId, int playerId, long seconds, string reason)
    {
        if (_bans == null || _users == null) {
            return CallStatus.Unavailable;
        }

        if (_users.GetUsername(playerId) is not { } name) {
            return CallStatus.NotFound;
        }

        if (!ModerationBanDuration.TryGetExpiry(_clock.GetUtcNow(), TimeSpan.FromSeconds(seconds), out var expiresAt)) {
            return new CallOutcome(CallStatus.Invalid, "The ban is too long.");
        }

        // The column for who banned holds 50 characters.
        var by = "plugin:" + pluginId;
        await _bans.BanAccount(by.Length > 50 ? by[..50] : by, playerId, name, reason.Length > 0 ? reason : "No reason specified.", expiresAt);

        return CallStatus.Ok;
    }

    public CallStatus Bubble(int playerId, string text, string image) =>
        Send(playerId, client => client.Send(new RoomNotificationComposer("plugin", new Dictionary<string, string> { ["display"] = "BUBBLE", ["message"] = text, ["image"] = image })));

    public async Task<(CallOutcome Outcome, int Count)> CountFurniAsync(int playerId, int definitionId)
    {
        if (_clients.GetClientByUserId(playerId)?.GetHabbo()?.Inventory is { } inventory) {
            return (CallStatus.Ok, inventory.Furniture.AllItems.Count(item => item.Definition.Id == definitionId));
        }

        if (_inventories == null || _users == null) {
            return (CallStatus.Unavailable, 0);
        }

        if (_users.GetUsername(playerId) == null) {
            return (CallStatus.NotFound, 0);
        }

        return (CallStatus.Ok, (await _inventories.Load(playerId)).Count(item => item.Definition.Id == definitionId));
    }

    /// <summary>Runs a change on the session of a player who is online, through a service that may be missing in this hotel.</summary>
    private Task<CallOutcome> OnlineAsync<TService>(TService? service, int playerId, Func<TService, GameClient, Task<CallOutcome>> change) where TService : class
    {
        if (service == null) {
            return Task.FromResult<CallOutcome>(CallStatus.Unavailable);
        }

        if (_clients.GetClientByUserId(playerId) is not { } client || client.GetHabbo() == null) {
            return Task.FromResult(NotOnline);
        }

        return change(service, client);
    }

    public async Task<IReadOnlyList<PlayerProfileRow>> ProfilesAsync(IReadOnlyList<int> ids, string name)
    {
        var found = new Dictionary<int, PlayerProfileRow>();
        var offline = new List<int>();

        foreach (var id in ids.Distinct()) {
            if (_clients.GetClientByUserId(id)?.GetHabbo() is { } habbo) {
                found[id] = Online(habbo);
            }
            else {
                offline.Add(id);
            }
        }

        var named = name.Length > 0 ? _clients.GetClientByUsername(name)?.GetHabbo() : null;

        if (named != null) {
            found[named.Id] = Online(named);
        }

        if (_profiles != null && (offline.Count > 0 || name.Length > 0 && named == null)) {
            foreach (var player in await _profiles.ReadAsync(offline, named == null ? name : "")) {
                found.TryAdd(player.Id, new(player, false));
            }
        }

        return found.Values.ToList();
    }

    private static PlayerProfileRow Online(Habbo habbo) => new(new(habbo.Id, habbo.Username ?? "", habbo.Look ?? "", Gender(habbo), habbo.Motto ?? "", 0), true);

    /// <summary>The hotel keeps the gender in either case. Plugins always get capitals.</summary>
    private static string Gender(Habbo habbo) => (habbo.Gender ?? "").ToUpperInvariant();

    public void RegisterKeys(string pluginId, IReadOnlyList<(string Key, string Description)> keys) =>
        _access?.RegisterKeys("plugin:" + pluginId, keys.Select(key => new PermissionDefinition(key.Key, pluginId,
            key.Description.Length > 0 ? key.Description : $"Allows {key.Key.Replace('.', ' ').Replace('_', ' ')}.")).ToArray());

    public void ForgetKeys(string pluginId, Action delete)
    {
        RegisterKeys(pluginId, []);
        delete();
        _access?.Reload();
    }

    public PlayerRightsRow RightsOf(int playerId, IReadOnlyList<string> keys, IReadOnlyList<string> numberKeys)
    {
        if (_clients.GetClientByUserId(playerId)?.GetHabbo()?.Access is not { } access) {
            return new(playerId, [], []);
        }

        return new(playerId, keys.Where(access.Can).ToArray(),
            numberKeys.Select(key => new RightNumber(key, access.Limit(key, int.MinValue))).Where(number => number.Value != int.MinValue).ToArray());
    }

    public bool SendToClient(int playerId, string name, int request, ReadOnlyMemory<byte> body)
    {
        if (_clients.GetClientByUserId(playerId) is not { } client || client.SkipsClientExtensions) {
            return false;
        }

        client.Send(new PluginMessageComposer(name, request, body));

        return true;
    }

    public void Audit(string pluginId, string text) => _logs.GetOrAdd("", _ => _loggers.CreateLogger("Plugin.Audit")).LogInformation("{Plugin} {What}", pluginId, text);

    public void WithOnlinePlayers(Action<IReadOnlyList<PlayerSnapshot>> use)
    {
        if (_game == null) {
            use([]);
        }
        else {
            _game.WithOnlinePlayers(use);
        }
    }

    public void WithOnlinePlayers(Action<IReadOnlyList<PlayerSnapshot>, IReadOnlyList<int>> use)
    {
        if (_game == null) {
            use([], []);
        }
        else {
            _game.WithOnlinePlayers(use);
        }
    }

    private CallStatus Send(int playerId, Action<GameClient> send)
    {
        if (_clients.GetClientByUserId(playerId) is not { } client) {
            return CallStatus.NotFound;
        }

        send(client);

        return CallStatus.Ok;
    }

    private static void PassOnChanges(ConcurrentDictionary<string, string> known, Func<string, string, string> read, Action<string, string>? changed)
    {
        foreach (var (key, last) in known.ToArray()) {
            var current = read(StoredKey(key), last);

            if (current != last) {
                known[key] = current;
                changed?.Invoke(key, current);
            }
        }
    }

    /// <summary>The chat command that stands for a plugin command in the hotel's command list.</summary>
    [NotInjected]
    private sealed class ChatCommand(HotelPluginEnvironment environment, string pluginId, PluginCommand command) : IChatCommand
    {
        public string PluginId => pluginId;
        public PluginCommand Command { get; set; } = command;
        public string Key => Command.Name;
        public string Parameters => Command.Usage;
        public string Description => Command.Description;
        public string Permission => Command.Permission;

        public void Execute(GameClient session, Room room, string[] parameters)
        {
            var habbo = session.GetHabbo();
            var player = new PlayerSnapshot(habbo.Id, habbo.Username, habbo.Look, Gender(habbo), habbo.Motto, (int)room.Id);

            if (!environment.Execute(pluginId, Key, player, parameters)) {
                session.SendWhisper(NotAvailable);
            }
        }
    }
}

/// <summary>Turns the owner's "plugins" command into actions and lines of text.</summary>
internal static class PluginConsole
{
    public const string Usage = "plugins list | info <id> | enable <id> | disable <id> | reload [id] | restart [id] | forget <id>"
        + " | status <id> | stop <id> <operation> [now] | start <id> <operation> [after <stop>] | cancel <operation>"
        + " | purge <id> estimate [page] | purge <id> plan <install> <removal> | purge <id> run <removal> <code> | purge <id> cancel <removal> | purge <id> status <removal> [page]";

    private const string OnlyOnTheConsole = "Use the server console for this.";

    /// <param name="staff">True for the command that staff use in the game. It can only list, show, disable and restart.</param>
    public static async Task<IReadOnlyList<string>> RunAsync(PluginManager manager, string[] arguments, bool staff) => arguments switch
    {
        ["list"] => List(manager),
        ["info", var id] => staff ? Info(manager, id).Select(AsText).ToList() : Info(manager, id),
        ["enable", var id] => [staff ? OnlyOnTheConsole : await manager.EnableAsync(id)],
        ["disable", var id] => [await manager.DisableAsync(id)],
        ["reload"] => [staff ? OnlyOnTheConsole : await manager.ReloadAsync()],
        ["reload", var id] => [staff ? OnlyOnTheConsole : await manager.ReloadAsync(id)],
        ["restart"] => [await manager.RestartAsync()],
        ["restart", var id] => [await manager.RestartAsync(id)],
        ["forget", var id] => [staff ? OnlyOnTheConsole : manager.Forget(id)],
        _ when IsOperation(arguments) => [staff ? OnlyOnTheConsole : arguments[0] == "purge" ? await PurgeAsync(manager, arguments[1..]) : Operate(manager, arguments)],
        _ => [Usage],
    };

    /// <summary>True for the words that Plus Manager uses to install and update plugins. They answer with one JSON object.</summary>
    public static bool IsOperation(string[] arguments) => arguments is ["status" or "stop" or "start" or "cancel" or "purge", ..];

    private static string Operate(PluginManager manager, string[] arguments) => arguments switch
    {
        ["status", var id] => manager.OperationStatus(id),
        ["stop", var id, var number] when PluginManifest.IsId(id) && IsNumber(number) => manager.StopOperation(id, number, now: false),
        ["stop", var id, var number, "now"] when PluginManifest.IsId(id) && IsNumber(number) => manager.StopOperation(id, number, now: true),
        ["start", var id, var number] when PluginManifest.IsId(id) && IsNumber(number) => manager.StartOperation(id, number, after: null),
        ["start", var id, var number, "after", var stop] when PluginManifest.IsId(id) && IsNumber(number) && IsNumber(stop) => manager.StartOperation(id, number, stop),
        ["cancel", var number] when IsNumber(number) => manager.CancelOperation(number),
        _ => Usage,
    };

    private static Task<string> PurgeAsync(PluginManager manager, string[] arguments) => arguments switch
    {
        [var id, "estimate"] when PluginManifest.IsId(id) => manager.EstimatePurgeAsync(id, 1),
        [var id, "estimate", var page] when PluginManifest.IsId(id) && IsPage(page, out var number) => manager.EstimatePurgeAsync(id, number),
        [var id, "plan", var install, var removal] when PluginManifest.IsId(id) && IsInstall(install, out var number) && IsNumber(removal) => manager.PlanPurgeAsync(id, number, removal),
        [var id, "run", var removal, var code] when PluginManifest.IsId(id) && IsNumber(removal) && IsNumber(code) => manager.RunPurgeAsync(id, removal, code),
        [var id, "cancel", var removal] when PluginManifest.IsId(id) && IsNumber(removal) => manager.CancelPurgeAsync(id, removal),
        [var id, "status", var removal] when PluginManifest.IsId(id) && IsNumber(removal) => manager.PurgeStatusAsync(id, removal, 1),
        [var id, "status", var removal, var page] when PluginManifest.IsId(id) && IsNumber(removal) && IsPage(page, out var number) => manager.PurgeStatusAsync(id, removal, number),
        _ => Task.FromResult(Usage),
    };

    private static bool IsInstall(string text, out long install) => long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out install) && install > 0;

    private static bool IsPage(string text, out int page) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out page) && page > 0;

    /// <summary>The number of an operation is made by the caller: 1 to 64 letters, digits and hyphens.</summary>
    private static bool IsNumber(string number) => number.Length is > 0 and <= 64 && number.All(letter => char.IsAsciiLetterOrDigit(letter) || letter == '-');

    /// <summary>The game shows the answer in an alert that draws HTML. Error reports come from players, so they must show as plain text.</summary>
    private static string AsText(string line) => line.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    private static IReadOnlyList<string> List(PluginManager manager)
    {
        var plugins = manager.List();

        return plugins.Count == 0
            ? ["There are no plugins in the plugins folder."]
            : plugins.Select(plugin => plugin is { State: PluginState.Rejected, Version: "" }
                ? $"{plugin.Name}  {plugin.State}  {plugin.Detail}"
                : $"{plugin.Id}  {plugin.Version}  {plugin.State}  {plugin.Detail}".TrimEnd()).ToList();
    }

    private static IReadOnlyList<string> Info(PluginManager manager, string id)
    {
        if (manager.Find(id) is not { } plugin) {
            return [$"The plugin '{id}' was not found in the plugins folder."];
        }

        return
        [
            $"{plugin.Name} ({plugin.Id}), version {plugin.Version}",
            $"State: {plugin.State}{(plugin.Detail.Length > 0 ? ". " + plugin.Detail : "")}",
            $"Process: {(plugin.Group.Length > 0 ? plugin.Group : "none")}, process id {plugin.ProcessId}, restarts {plugin.Restarts}",
            $"Calls: {plugin.Calls}, failed handlers: {plugin.Failures}",
            $"Hooks: answered {plugin.HooksAnswered}, late {plugin.HookTimeouts}, skipped {plugin.HooksSkipped}. Events dropped: {plugin.EventsDropped}",
            $"Events: {plugin.EventsWaiting} wait to be sent, {plugin.EventsUnsaved} are sent and not saved yet",
            $"Events in the plugin process that wait to be handled: {plugin.EventsInProcess}",
            $"Client messages: number {plugin.Messages}, client parts ready {plugin.ClientPartsReady}, in {plugin.MessagesIn}, out {plugin.MessagesOut}, dropped {plugin.MessagesDropped}, ready refused {plugin.ReadyRefused}",
            $"Client errors: {plugin.ClientErrorCount}{(plugin.ClientErrors.Count > 0 ? ", last: " + string.Join(" | ", plugin.ClientErrors) : "")}",
            $"Commands: {(plugin.Commands.Count > 0 ? string.Join(", ", plugin.Commands) : "none")}",
            $"File: {plugin.Path}",
        ];
    }
}
