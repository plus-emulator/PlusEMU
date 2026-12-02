using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Plus.Core.Language;
using Plus.Core.Settings;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.Chat.Commands;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.Grants;
using Plus.Plugin.Protocol;
using Plus.Plugins.Storage;
using Plus.Utilities.DependencyInjection;

namespace Plus.Plugins;

/// <summary>Connects the plugin manager to the running hotel.</summary>
internal sealed class HotelPluginEnvironment : IPluginEnvironment
{
    private const string NotAvailable = "This command is not available right now.";

    private readonly ICommandManager _commands;
    private readonly IGameClientManager _clients;
    private readonly ISettingsManager _settings;
    private readonly ILanguageManager _texts;
    private readonly ILoggerFactory _loggers;
    private readonly GamePlugins? _game;
    private readonly IUserMaintenanceService? _maintenance;
    private readonly IUserGrantService? _grants;
    private readonly PluginProfileStore? _profiles;
    private readonly ConcurrentDictionary<string, ChatCommand> _added = new();
    private readonly ConcurrentDictionary<string, string> _settingValues = new();
    private readonly ConcurrentDictionary<string, string> _textValues = new();
    private readonly ConcurrentDictionary<string, ILogger> _logs = new();

    public HotelPluginEnvironment(ICommandManager commands, IGameClientManager clients, ISettingsManager settings, ILanguageManager texts, ILoggerFactory loggers,
        GamePlugins? game = null, IPluginStorage? storage = null, IUserMaintenanceService? maintenance = null, IUserGrantService? grants = null,
        PluginProfileStore? profiles = null)
    {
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
        settings.Reloaded += () => PassOnChanges(_settingValues, settings.Ensure, SettingChanged);
        texts.Reloaded += () => PassOnChanges(_textValues, texts.Ensure, TextChanged);
    }

    public IPluginStorage? Storage { get; }

    /// <summary>Runs a plugin command for a player. Returns false when the plugin does not take it right now.</summary>
    public Func<string, string, PlayerSnapshot, string[], bool> Execute { get; set; } = (_, _, _, _) => false;

    /// <summary>Raised with the key and the new value when the owner changed a setting of a plugin.</summary>
    public event Action<string, string>? SettingChanged;

    public event Action<string, string>? TextChanged;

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

    public void WithOnlinePlayers(Action<IReadOnlyList<PlayerSnapshot>> use)
    {
        if (_game == null) {
            use([]);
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
            var player = new PlayerSnapshot(habbo.Id, habbo.Username, habbo.Look, habbo.Gender, habbo.Motto, (int)room.Id);

            if (!environment.Execute(pluginId, Key, player, parameters)) {
                session.SendWhisper(NotAvailable);
            }
        }
    }
}

/// <summary>Turns the owner's "plugins" command into actions and lines of text.</summary>
internal static class PluginConsole
{
    public const string Usage = "plugins list | info <id> | enable <id> | disable <id> | reload [id] | restart [id]";

    private const string OnlyOnTheConsole = "Use the server console for this.";

    /// <param name="staff">True for the command that staff use in the game. It can only list, show, disable and restart.</param>
    public static async Task<IReadOnlyList<string>> RunAsync(PluginManager manager, string[] arguments, bool staff) => arguments switch
    {
        ["list"] => List(manager),
        ["info", var id] => Info(manager, id),
        ["enable", var id] => [staff ? OnlyOnTheConsole : await manager.EnableAsync(id)],
        ["disable", var id] => [await manager.DisableAsync(id)],
        ["reload"] => [staff ? OnlyOnTheConsole : await manager.ReloadAsync()],
        ["reload", var id] => [staff ? OnlyOnTheConsole : await manager.ReloadAsync(id)],
        ["restart"] => [await manager.RestartAsync()],
        ["restart", var id] => [await manager.RestartAsync(id)],
        _ => [Usage],
    };

    private static IReadOnlyList<string> List(PluginManager manager)
    {
        var plugins = manager.List();

        return plugins.Count == 0
            ? ["There are no plugins in the plugins folder."]
            : plugins.Select(plugin => plugin.State == PluginState.Rejected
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
            $"Commands: {(plugin.Commands.Count > 0 ? string.Join(", ", plugin.Commands) : "none")}",
            $"File: {plugin.Path}",
        ];
    }
}
