using Plus.Plugin.Protocol;

namespace Plus.Plugins;

internal sealed record PluginCommand(string Name, string Description, string Usage, string Permission);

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
}

internal interface IPluginChild : IDisposable
{
    /// <summary>Bytes that the plugin process sends.</summary>
    Stream FromChild { get; }

    /// <summary>Bytes for the plugin process.</summary>
    Stream ToChild { get; }

    int ProcessId { get; }
    bool HasExited { get; }

    /// <summary>The memory the process uses right now, in bytes. 0 when it is not known.</summary>
    long MemoryBytes { get; }

    void Kill();
}

internal interface IPluginProcessLauncher
{
    IPluginChild Start(string group, PluginOptions options);
}

/// <summary>Starts a plugin process from an executable that understands <c>--plugin-host</c>.</summary>
internal sealed class PluginProcessLauncher : IPluginProcessLauncher
{
    public PluginProcessLauncher(string executable, IReadOnlyList<string> leadingArguments) => throw new NotImplementedException();

    /// <summary>The launcher for a running emulator: it starts its own executable again.</summary>
    public static PluginProcessLauncher ForThisProcess() => throw new NotImplementedException();

    public IPluginChild Start(string group, PluginOptions options) => throw new NotImplementedException();
}
