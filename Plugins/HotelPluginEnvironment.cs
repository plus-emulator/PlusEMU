using Microsoft.Extensions.Logging;
using Plus.Core.Language;
using Plus.Core.Settings;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Rooms.Chat.Commands;
using Plus.Plugin.Protocol;

namespace Plus.Plugins;

/// <summary>Connects the plugin manager to the running hotel.</summary>
internal sealed class HotelPluginEnvironment : IPluginEnvironment
{
    public HotelPluginEnvironment(ICommandManager commands, IGameClientManager clients, ISettingsManager settings, ILanguageManager texts, ILoggerFactory loggers) =>
        throw new NotImplementedException();

    /// <summary>Runs a plugin command for a player. Returns false when the plugin does not take it right now.</summary>
    public Func<string, string, PlayerSnapshot, string[], bool> Execute { get; set; } = (_, _, _, _) => false;

    /// <summary>Raised with the key and the new value when the owner changed a setting of a plugin.</summary>
    public event Action<string, string>? SettingChanged;

    public event Action<string, string>? TextChanged;

    public bool TryAddCommand(string pluginId, PluginCommand command, out string error) => throw new NotImplementedException();

    public void RemoveCommand(string pluginId, string name) => throw new NotImplementedException();

    public string EnsureSetting(string key, string defaultValue) => throw new NotImplementedException();

    public string EnsureText(string key, string defaultValue) => throw new NotImplementedException();

    public CallStatus Whisper(int playerId, string text) => throw new NotImplementedException();

    public CallStatus Alert(int playerId, string text) => throw new NotImplementedException();

    public void Log(string pluginId, PluginLogLevel level, string message) => throw new NotImplementedException();
}

/// <summary>Turns the owner's "plugins" command into actions and lines of text.</summary>
internal static class PluginConsole
{
    public const string Usage = "plugins list | info <id> | enable <id> | disable <id> | reload [id] | restart [id]";

    /// <param name="staff">True for the command that staff use in the game. It can only list, show, disable and restart.</param>
    public static Task<IReadOnlyList<string>> RunAsync(PluginManager manager, string[] arguments, bool staff) => throw new NotImplementedException();
}
