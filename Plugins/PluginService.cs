using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Plus.Core;
using Plus.Core.Language;
using Plus.Core.Settings;
using Plus.HabboHotel.GameClients;
using Plus.Database;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Rooms.Chat.Commands;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.Grants;
using Plus.Plugins.Storage;

namespace Plus.Plugins;

public interface IPluginService
{
    IReadOnlyList<PluginStatus> List();

    /// <summary>Runs the words after "plugins" and returns the lines to show.</summary>
    /// <param name="staff">True for the command that staff use in the game.</param>
    Task<IReadOnlyList<string>> RunCommandAsync(string[] arguments, bool staff);

    /// <summary>Asks the plugins to stop and ends the plugin processes. Safe to call more than once.</summary>
    Task StopAsync();
}

/// <summary>Runs the plugin manager as part of the hotel.</summary>
internal sealed class PluginService : IPluginService, IStartable
{
    private readonly PluginManager _manager;
    private readonly ILogger<PluginService> _logger;

    public PluginService(IOptions<PluginOptions> options, ICommandManager commands, IGameClientManager clients, ISettingsManager settings, ILanguageManager texts,
        ILoggerFactory loggers, TimeProvider clock, GamePlugins game, IPluginStorage storage, IUserMaintenanceService maintenance, IUserGrantService grants, IDatabase database, IAccessControl access)
    {
        _logger = loggers.CreateLogger<PluginService>();
        var environment = new HotelPluginEnvironment(commands, clients, settings, texts, loggers, game, storage, maintenance, grants, new PluginProfileStore(database), access);
        _manager = new(options.Value, PluginProcessLauncher.ForThisProcess(), environment, _logger, clock);
        environment.Execute = (plugin, command, player, arguments) => _manager.ExecuteCommand(plugin, command, player, arguments);
        environment.SettingChanged += _manager.SettingChanged;
        environment.TextChanged += _manager.TextChanged;

        if (options.Value.Enabled) {
            game.Attach(new PluginEvents(_manager));
        }
    }

    // Plugins start after the hotel's own services, so everything they can reach is ready.
    public int StartOrder => 100;

    public async Task Start()
    {
        try {
            await _manager.StartAsync();
        }
        catch (Exception e) {
            // The hotel starts without plugins rather than not at all.
            _logger.LogError(e, "The plugins could not be started");

            return;
        }

        var plugins = _manager.List();

        if (plugins.Count > 0) {
            _logger.LogInformation("Plugins: {Active} of {Total} are running.", plugins.Count(plugin => plugin.State == PluginState.Active), plugins.Count);
        }

        foreach (var plugin in plugins.Where(plugin => plugin.State is PluginState.Rejected or PluginState.Failed)) {
            _logger.LogWarning("Plugin {Plugin} is {State}: {Detail}", plugin.State == PluginState.Rejected ? plugin.Name : plugin.Id, plugin.State, plugin.Detail);
        }
    }

    public IReadOnlyList<PluginStatus> List() => _manager.List();

    public Task<IReadOnlyList<string>> RunCommandAsync(string[] arguments, bool staff) => PluginConsole.RunAsync(_manager, arguments, staff);

    public Task StopAsync() => _manager.StopAsync();
}
