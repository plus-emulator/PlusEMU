using Microsoft.Extensions.Logging;
using Plus.Plugin.Protocol;

namespace Plus.Plugins;

/// <summary>Finds the plugins in the folder, runs them in plugin processes and keeps them running.</summary>
internal sealed class PluginManager : IAsyncDisposable
{
    public PluginManager(PluginOptions options, IPluginProcessLauncher launcher, IPluginEnvironment environment, ILogger logger, TimeProvider clock) =>
        throw new NotImplementedException();

    /// <summary>Starts every enabled plugin. Returns when each one is active or has failed, or when the start limit has passed.</summary>
    public Task StartAsync() => throw new NotImplementedException();

    public IReadOnlyList<PluginStatus> List() => throw new NotImplementedException();

    public PluginStatus? Find(string id) => throw new NotImplementedException();

    /// <summary>Each owner action returns one line for the console.</summary>
    public Task<string> EnableAsync(string id) => throw new NotImplementedException();

    public Task<string> DisableAsync(string id) => throw new NotImplementedException();

    /// <summary>Reads the folder again and restarts what changed. With an id, only that plugin's process.</summary>
    public Task<string> ReloadAsync(string? id = null) => throw new NotImplementedException();

    public Task<string> RestartAsync(string? id = null) => throw new NotImplementedException();

    /// <summary>Hands a chat command to its plugin and returns at once. False when the plugin is not running.</summary>
    public bool ExecuteCommand(string pluginId, string command, in PlayerSnapshot player, string[] arguments) => throw new NotImplementedException();

    public void SettingChanged(string key, string value) => throw new NotImplementedException();

    public void TextChanged(string key, string value) => throw new NotImplementedException();

    /// <summary>Asks the plugins to stop and ends the plugin processes.</summary>
    public Task StopAsync() => throw new NotImplementedException();

    public ValueTask DisposeAsync() => throw new NotImplementedException();
}
