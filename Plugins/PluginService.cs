using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Plus.Core;
using Plus.Core.FigureData;
using Plus.Core.Language;
using Plus.Core.Settings;
using Plus.HabboHotel.Catalog;
using Plus.HabboHotel.GameClients;
using Plus.Database;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Moderation;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.Chat.Commands;
using Plus.HabboHotel.Rooms.Chat.Pets.Locale;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.Effects;
using Plus.HabboHotel.Users.Grants;
using Plus.HabboHotel.Users.Inventory.Furniture;
using Plus.Plugins.Purge;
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

    /// <summary>True when a running plugin has an RCON command with this name.</summary>
    bool HasRconCommand(string command) => false;

    /// <summary>Runs an RCON command of a plugin and returns its answer, or null when no running plugin has the command.</summary>
    Task<RconAnswer?> RunRconAsync(string command, string[] arguments) => Task.FromResult<RconAnswer?>(null);
}

/// <param name="Ok">False when the command failed or gave no answer in time.</param>
/// <param name="Text">The text of the plugin for the RCON client, or why there is none.</param>
/// <param name="Busy">True when the plugin takes no command at this moment. The RCON client can try again.</param>
public readonly record struct RconAnswer(bool Ok, string Text, bool Busy = false);

/// <summary>Runs the plugin manager as part of the hotel.</summary>
internal sealed class PluginService : IPluginService, IStartable
{
    private readonly PluginManager _manager;
    private readonly ILogger<PluginService> _logger;
    private readonly PluginStorage? _storage;
    private readonly TimeProvider _clock;
    private ITimer? _oldKeys;

    public PluginService(IOptions<PluginOptions> options, ICommandManager commands, IGameClientManager clients, ISettingsManager settings, ILanguageManager texts,
        ILoggerFactory loggers, TimeProvider clock, GamePlugins game, IPluginStorage storage, IUserMaintenanceService maintenance, IUserGrantService grants, IDatabase database, IAccessControl access,
        IUserProfileService looks, IModeratorActionService moderation, IModerationManager bans, IAvatarEffectService effects, IFurnitureInventoryLoader inventories, IModeratorUserLookup users,
        IPluginRegistrationStore? registrations = null, IItemDataManager? items = null, IRoomManager? rooms = null, IRoomDataLoader? roomData = null,
        IRoomItemPlacementService? placement = null, IRoomItemPickupService? pickup = null, IRoomCreationService? creation = null, IRoomCopyService? copier = null,
        IRoomOwnerService? owners = null, IFigureDataManager? figures = null, IPetLocale? petLocale = null, IInventoryClearService? inventoryDelete = null, ICatalogManager? catalog = null)
    {
        _logger = loggers.CreateLogger<PluginService>();
        var environment = new HotelPluginEnvironment(commands, clients, settings, texts, loggers, game, storage, maintenance, grants, new PluginProfileStore(database), access,
            looks, moderation, bans, effects, inventories, users, clock)
        {
            Registrations = registrations == null ? null : new PluginRegistrations(registrations),
            FurnitureRows = registrations == null ? null : new PluginFurnitureRows(database),
            Purge = new PluginPurge(database),
            Items = items,
            Catalog = catalog,
            Rooms = rooms,
            RoomData = roomData,
            Placement = placement,
            Pickup = pickup,
            Creation = creation,
            Copier = copier,
            Owners = owners,
            Figures = figures,
            PetLocale = petLocale,
            InventoryDelete = inventoryDelete,
        };
        _manager = new(options.Value, PluginProcessLauncher.ForThisProcess(), environment, _logger, clock);
        environment.Execute = (plugin, command, player, arguments) => _manager.ExecuteCommand(plugin, command, player, arguments);
        environment.SettingChanged += _manager.SettingChanged;
        environment.TextChanged += _manager.TextChanged;

        if (options.Value.Enabled) {
            game.Attach(new PluginEvents(_manager));
            game.WiredGate = new PluginHookGate(_manager);
        }

        _storage = storage as PluginStorage;
        _clock = clock;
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

        _oldKeys = _clock.CreateTimer(_ => ForgetOldKeys(), null, TimeSpan.FromMinutes(5), TimeSpan.FromHours(6));
        var plugins = _manager.List();

        if (plugins.Count > 0) {
            _logger.LogInformation("Plugins: {Active} of {Total} are running.", plugins.Count(plugin => plugin.State == PluginState.Active), plugins.Count);
        }

        foreach (var plugin in plugins.Where(plugin => plugin.State is PluginState.Rejected or PluginState.Failed)) {
            _logger.LogWarning("Plugin {Plugin} is {State}: {Detail}", plugin.State == PluginState.Rejected ? plugin.Name : plugin.Id, plugin.State, plugin.Detail);
        }
    }

    public IReadOnlyList<PluginStatus> List() => _manager.List();

    public bool HasRconCommand(string command) => _manager.HasRconCommand(command);

    public Task<RconAnswer?> RunRconAsync(string command, string[] arguments) => _manager.RunRconAsync(command, arguments);

    public Task<IReadOnlyList<string>> RunCommandAsync(string[] arguments, bool staff) => PluginConsole.RunAsync(_manager, arguments, staff);

    public Task StopAsync()
    {
        _oldKeys?.Dispose();

        return _manager.StopAsync();
    }

    /// <summary>Once-only keys are kept for a set time. This removes the older ones, a few minutes after the start and then every six hours.</summary>
    private async void ForgetOldKeys()
    {
        try {
            if (_storage != null && await _storage.DeleteOldOnceKeysAsync() is > 0 and var removed) {
                _logger.LogInformation("Removed {Keys} once-only keys of plugins that were older than the keep time.", removed);
            }
        }
        catch (Exception e) {
            _logger.LogWarning(e, "The old once-only keys of plugins could not be removed");
        }
    }
}
