using System.Collections.Frozen;
using System.Data;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MySqlConnector;
using Plus.Communication.Flash;
using Plus.Core.Language;
using Plus.Core.Settings;
using Plus.Database;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Rooms;
using Plus.Communication.Packets.Outgoing;
using Plus.HabboHotel.Rooms.Chat.Commands;
using Plus.HabboHotel.Rooms.Chat.Commands.Administrator;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.Grants;
using Plus.Plugin.Protocol;
using Plus.Plugins;
using Xunit;

namespace Plus.Tests;

public partial class PlacedFurniRoomTests
{
    private CommandManager HotelCommands(params ICommandBase[] commands) =>
        new(commands, Proxy<IGameClientManager>((method, _) => method == "GetClientByUsername" ? _client : throw new InvalidOperationException(method)), _database, _interactionClock, NullLogger<CommandManager>.Instance);

    private HotelPluginEnvironment HotelBridge(ICommandManager commands, BridgeValues? settings = null, BridgeValues? texts = null) =>
        new(commands, Proxy<IGameClientManager>((method, args) => method == "GetClientByUserId" && (int)args[0]! == 7 ? _client : null), settings ?? new(), texts ?? new(), NullLoggerFactory.Instance);

    private void Allow(params string[] keys) =>
        _client.GetHabbo().Access = UserAccess.Create([], keys.Select(key => new UserPermissionOverride(key, false)), keys);

    [Fact]
    public async Task TheHotelGivesAndTakesEveryCurrencyItKnows()
    {
        var calls = new List<string>();
        var maintenance = Proxy<IUserMaintenanceService>((method, args) =>
        {
            calls.Add($"{method} {args[0]} {args[1]} {args[2]}");

            return Task.FromResult((int)args[0]! switch
            {
                404 => GrantOutcome.Fail(GrantOutcome.UserNotFound),
                402 => GrantOutcome.Fail(GrantOutcome.InsufficientBalance),
                _ => GrantOutcome.Success(new { }),
            });
        });
        IPluginEnvironment bridge = new HotelPluginEnvironment(HotelCommands(), Proxy<IGameClientManager>((_, _) => null), new BridgeValues(), new BridgeValues(), NullLoggerFactory.Instance, maintenance: maintenance);

        Assert.Equal(CallStatus.Ok, (await bridge.ChangeCurrencyAsync(42, -1, 50)).Status);
        Assert.Equal(CallStatus.Ok, (await bridge.ChangeCurrencyAsync(42, 0, 7)).Status);
        Assert.Equal(CallStatus.Ok, (await bridge.ChangeCurrencyAsync(42, 5, -20)).Status);
        Assert.Equal(CallStatus.NotFound, (await bridge.ChangeCurrencyAsync(404, -1, 5)).Status);
        Assert.Equal(new CallOutcome(CallStatus.Invalid, "The player does not have enough of this currency."), await bridge.ChangeCurrencyAsync(402, 5, -9));
        Assert.Equal(CallStatus.Ok, (await bridge.ChangeCurrencyAsync(42, 103, 3)).Status);
        Assert.Equal(CallStatus.Ok, (await bridge.ChangeCurrencyAsync(42, 104, 8)).Status);
        Assert.Equal(CallStatus.Ok, (await bridge.ChangeCurrencyAsync(42, 104, -2)).Status);
        Assert.Equal(new CallOutcome(CallStatus.Invalid, "This hotel has no currency with the number -2."), await bridge.ChangeCurrencyAsync(42, -2, 5));

        Assert.Equal(["GiveCurrency 42 -1 50", "GiveCurrency 42 0 7", "TakeCurrency 42 5 20", "GiveCurrency 404 -1 5", "TakeCurrency 402 5 9",
            "GiveCurrency 42 103 3", "GiveCurrency 42 104 8", "TakeCurrency 42 104 2"], calls);
    }

    [Fact]
    public async Task TheHotelGivesAndTakesBadges()
    {
        var calls = new List<string>();
        var grants = Proxy<IUserGrantService>((method, args) =>
        {
            calls.Add($"{method} {args[0]} {args[1]}");

            return Task.FromResult((string)args[1]! == "NOPE" ? GrantOutcome.Fail(GrantOutcome.UnknownBadge) : GrantOutcome.Success(new { }));
        });
        IPluginEnvironment bridge = new HotelPluginEnvironment(HotelCommands(), Proxy<IGameClientManager>((_, _) => null), new BridgeValues(), new BridgeValues(), NullLoggerFactory.Instance, grants: grants);

        Assert.Equal(CallStatus.Ok, (await bridge.ChangeBadgeAsync(42, "ACH_1", take: false)).Status);
        Assert.Equal(CallStatus.Ok, (await bridge.ChangeBadgeAsync(42, "ACH_1", take: true)).Status);
        Assert.Equal(CallStatus.Invalid, (await bridge.ChangeBadgeAsync(42, "NOPE", take: false)).Status);

        Assert.Equal(["GiveBadge 42 ACH_1", "TakeBadge 42 ACH_1", "GiveBadge 42 NOPE"], calls);
    }

    [Fact]
    public async Task TheHotelTakesABadgeAlsoFromAPlayerWhoIsOnline()
    {
        var grants = Proxy<IUserGrantService>((method, _) => Task.FromResult(method == nameof(IUserGrantService.TakeBadge)
            ? GrantOutcome.Fail(GrantOutcome.UserOnline) : GrantOutcome.Success(new { removed = true })));
        IPluginEnvironment bridge = new HotelPluginEnvironment(HotelCommands(), Proxy<IGameClientManager>((_, _) => null), new BridgeValues(), new BridgeValues(), NullLoggerFactory.Instance, grants: grants);

        Assert.Equal(CallStatus.Ok, (await bridge.ChangeBadgeAsync(42, "ACH_1", take: true)).Status);
    }

    [Fact]
    public async Task TheProfileOfAPlayerWhoIsOnlineComesFromTheSession()
    {
        EnterAsOwner();
        _client.GetHabbo().Look = "hr-1";
        _client.GetHabbo().Gender = "F";
        _client.GetHabbo().Motto = "live";
        IPluginEnvironment bridge = HotelBridge(HotelCommands());

        var profile = Assert.Single(await bridge.ProfilesAsync([7], ""));

        Assert.Equal(new PlayerProfileRow(new(7, "owner", "hr-1", "F", "live", 0), true), profile);
    }

    [Fact]
    public void TheHotelTellsWhichKeysAndNumbersAPlayerHas()
    {
        EnterAsOwner();
        var role = new AccessRole(3, "vip", "VIP", 10, 1, "", false, ["keeper.vip", "chat.filter_bypass"], new Dictionary<string, int> { ["keeper.max_notes"] = 12 }.ToFrozenDictionary());
        _client.GetHabbo().Access = UserAccess.Create([new RoleAssignment(role, null)], registry: ["keeper.vip", "keeper.use", "chat.filter_bypass"]);
        IPluginEnvironment bridge = HotelBridge(HotelCommands());

        var rights = bridge.RightsOf(7, ["keeper.vip", "keeper.use", "chat.filter_bypass"], ["keeper.max_notes", "keeper.other_number"]);

        Assert.Equal(["keeper.vip", "chat.filter_bypass"], rights.Keys);
        Assert.Equal([new RightNumber("keeper.max_notes", 12)], rights.Numbers);
        Assert.Empty(bridge.RightsOf(999, ["keeper.vip"], ["keeper.max_notes"]).Keys);
    }

    [Fact]
    public void TheHotelRegistersPluginKeysAndPassesOnAChangeOfRights()
    {
        var registered = new List<(string Owner, string[] Keys)>();
        Action<Habbo>? changed = null;
        var access = Proxy<IAccessControl>((method, args) =>
        {
            switch (method) {
                case "RegisterKeys":
                    registered.Add(((string)args[0]!, ((IReadOnlyCollection<PermissionDefinition>)args[1]!).Select(key => $"{key.Key}|{key.Category}|{key.Description}").ToArray()));
                    break;
                case "add_AccessChanged":
                    changed += (Action<Habbo>)args[0]!;
                    break;
            }

            return null;
        });
        var bridge = new HotelPluginEnvironment(HotelCommands(), Proxy<IGameClientManager>((_, _) => null), new BridgeValues(), new BridgeValues(), NullLoggerFactory.Instance, access: access);
        var seen = new List<int>();
        bridge.RightsChanged += seen.Add;

        ((IPluginEnvironment)bridge).RegisterKeys("keeper", [("keeper.vip", "Gets the VIP mark"), ("keeper.use", "")]);
        changed!(_client.GetHabbo());

        Assert.Equal("plugin:keeper", registered[0].Owner);
        Assert.Equal(["keeper.vip|keeper|Gets the VIP mark", "keeper.use|keeper|Allows keeper use."], registered[0].Keys);
        Assert.Equal([7], seen);
    }

    [Fact]
    public async Task StaffWithTheKeySeeThePluginsAndOthersDoNot()
    {
        EnterAsOwner();
        _client.GetHabbo().Client = _client;
        var service = new StaffPluginService();
        var commands = HotelCommands(new PluginsCommand(new ServiceCollection().AddSingleton<IPluginService>(service).BuildServiceProvider()));

        Assert.False(await commands.Parse(_client, ":plugins list"));
        Assert.Empty(service.Runs);

        Allow(PermissionKeys.CommandPlugins);
        _client.Packets.Clear();
        Assert.True(await commands.Parse(_client, ":plugins info levels"));
        await service.Done.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await PluginHarnessWait(() => _client.Sent.Contains(ServerPacketHeader.BroadcastMessageAlertComposer));

        // The command in the game is the staff form: it cannot switch a plugin on or read the folder again.
        Assert.Equal(["info", "levels"], service.Runs[0].Arguments);
        Assert.True(service.Runs[0].Staff);
    }

    private static async Task PluginHarnessWait(Func<bool> done)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);

        while (!done() && DateTime.UtcNow < deadline) {
            await Task.Delay(10);
        }

        Assert.True(done());
    }

    private sealed class StaffPluginService : IPluginService
    {
        public List<(string[] Arguments, bool Staff)> Runs { get; } = [];
        public TaskCompletionSource Done { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public IReadOnlyList<PluginStatus> List() => [];

        public Task<IReadOnlyList<string>> RunCommandAsync(string[] arguments, bool staff)
        {
            Runs.Add((arguments, staff));
            Done.TrySetResult();

            return Task.FromResult<IReadOnlyList<string>>(["Levels (levels), version 1.0.0", "State: Active"]);
        }

        public Task StopAsync() => Task.CompletedTask;
    }

    [Fact]
    public void ACommandAddedWhileTheHotelRunsCannotTakeANameThatExists()
    {
        var commands = HotelCommands(new BridgeCommand("about"));
        var own = new BridgeCommand("level");

        Assert.False(commands.TryRegister(new BridgeCommand("about")));
        Assert.True(commands.TryRegister(own));
        Assert.False(commands.TryRegister(new BridgeCommand("level")));
        Assert.True(commands.TryGetCommand("level", out var found));
        Assert.Same(own, found);
    }

    [Fact]
    public void OnlyTheCommandThatWasAddedCanBeRemoved()
    {
        var commands = HotelCommands(new BridgeCommand("about"));
        var own = new BridgeCommand("level");
        commands.TryRegister(own);

        Assert.False(commands.Unregister(new BridgeCommand("level")));
        Assert.True(commands.TryGetCommand("level", out _));
        Assert.True(commands.Unregister(own));
        Assert.False(commands.TryGetCommand("level", out _));
        Assert.False(commands.Unregister(own));
    }

    [Fact]
    public async Task APluginCommandRunsInItsPluginForAPlayerWhoMayUseIt()
    {
        EnterAsOwner();
        var commands = HotelCommands();
        var bridge = HotelBridge(commands);
        var runs = new List<(string Plugin, string Command, PlayerSnapshot Player, string[] Arguments)>();
        bridge.Execute = (plugin, command, player, arguments) =>
        {
            runs.Add((plugin, command, player, arguments));

            return true;
        };

        Assert.True(bridge.TryAddCommand("levels", new("level", "Shows your level", "[name]", "levels.use"), out _));
        Assert.True(bridge.TryAddCommand("levels", new("top", "Shows the best players", "", ""), out _));

        Assert.False(await commands.Parse(_client, ":level someone"));
        Assert.Empty(runs);

        Allow("levels.use");
        Assert.True(await commands.Parse(_client, ":level someone else"));
        Assert.True(await commands.Parse(_client, ":top"));

        Assert.Equal(2, runs.Count);
        Assert.Equal(("levels", "level"), (runs[0].Plugin, runs[0].Command));
        Assert.Equal(new[] { "someone", "else" }, runs[0].Arguments);
        Assert.Equal((7, "owner", (int)RoomId), (runs[0].Player.Id, runs[0].Player.Name, runs[0].Player.RoomId));
        Assert.Equal("top", runs[1].Command);
    }

    [Fact]
    public async Task APluginThatIsDownTellsThePlayerThatTheCommandIsNotAvailable()
    {
        EnterAsOwner();
        var commands = HotelCommands();
        var bridge = HotelBridge(commands);
        bridge.TryAddCommand("levels", new("top", "", "", ""), out _);

        Assert.True(await commands.Parse(_client, ":top"));

        Assert.Equal("This command is not available right now.", LastWhisper());
    }

    [Fact]
    public void APluginCannotTakeACoreCommandOrTheCommandOfAnotherPlugin()
    {
        var commands = HotelCommands(new BridgeCommand("about"));
        var bridge = HotelBridge(commands);

        Assert.False(bridge.TryAddCommand("levels", new("about", "", "", ""), out var coreError));
        Assert.Contains("about", coreError);
        Assert.True(bridge.TryAddCommand("levels", new("top", "", "", ""), out _));
        Assert.True(bridge.TryAddCommand("levels", new("top", "again after a restart", "", ""), out _));
        Assert.False(bridge.TryAddCommand("ranks", new("top", "", "", ""), out var pluginError));
        Assert.Contains("top", pluginError);

        bridge.RemoveCommand("ranks", "top");
        Assert.True(commands.TryGetCommand("top", out _));
        bridge.RemoveCommand("levels", "top");
        Assert.False(commands.TryGetCommand("top", out _));
        Assert.True(commands.TryGetCommand("about", out _));
    }

    [Fact]
    public void AWhisperReachesAnOnlinePlayerAndAnOfflinePlayerIsNotFound()
    {
        EnterAsOwner();
        var bridge = HotelBridge(HotelCommands());

        Assert.Equal(CallStatus.Ok, bridge.Whisper(7, "You are level 3."));
        Assert.Equal("You are level 3.", LastWhisper());
        Assert.Equal(CallStatus.NotFound, bridge.Whisper(8, "nobody"));
        Assert.Equal(CallStatus.NotFound, bridge.Alert(8, "nobody"));
        Assert.Equal(CallStatus.Ok, bridge.Alert(7, "An alert."));
    }

    [Fact]
    public void AMessageOfAPluginGoesToTheClientOfAnOnlinePlayerAsOnePluginPacket()
    {
        EnterAsOwner();
        var bridge = HotelBridge(HotelCommands());
        _client.Packets.Clear();

        Assert.True(bridge.SendToClient(7, "talker.state", 5, "{\"level\":3}"u8.ToArray()));
        Assert.False(bridge.SendToClient(8, "talker.state", 0, "{}"u8.ToArray()));

        var packet = new FlashIncomingPacket { Buffer = Assert.Single(_client.Packets, packet => packet.Header == ServerPacketHeader.PluginMessageComposer).Body };
        Assert.Equal("talker.state", packet.ReadString());
        Assert.Equal(5, packet.ReadInt());
        Assert.Equal(11, packet.ReadInt());
        var body = new byte[11];
        packet.ReadBytes(body);
        Assert.Equal("{\"level\":3}", System.Text.Encoding.UTF8.GetString(body));
        Assert.False(packet.HasDataRemaining());
    }

    [Fact]
    public void AChangedSettingOfAPluginIsPassedOnAfterAReload()
    {
        var settings = new BridgeValues();
        var texts = new BridgeValues();
        settings.Values["plugin.levels.old"] = "7";
        settings.Values["levels.hotel"] = "a setting of the hotel itself";
        var bridge = HotelBridge(HotelCommands(), settings, texts);
        var changedSettings = new List<(string, string)>();
        var changedTexts = new List<(string, string)>();
        bridge.SettingChanged += (key, value) => changedSettings.Add((key, value));
        bridge.TextChanged += (key, value) => changedTexts.Add((key, value));

        Assert.Equal("5", bridge.EnsureSetting("levels.xp", "5"));
        Assert.Equal("7", bridge.EnsureSetting("levels.old", "1"));
        Assert.Equal("mine", bridge.EnsureSetting("levels.hotel", "mine"));
        Assert.Equal("Hello", bridge.EnsureText("levels.hello", "Hello"));
        Assert.Equal("5", settings.Values["plugin.levels.xp"]);
        Assert.False(settings.Values.ContainsKey("levels.xp"));

        settings.Values["plugin.levels.xp"] = "9";
        settings.Values["hotel.name"] = "Other";
        settings.RaiseReloaded();
        texts.Values["plugin.levels.hello"] = "Hallo";
        texts.RaiseReloaded();
        settings.RaiseReloaded();

        Assert.Equal([("levels.xp", "9")], changedSettings);
        Assert.Equal([("levels.hello", "Hallo")], changedTexts);
    }

    [RoomComponentDatabaseFact]
    public async Task SettingsAndTextsAreStoredOnceAndKeepWhatTheOwnerSet()
    {
        var root = Environment.GetEnvironmentVariable("ROOM_COMPONENT_DATABASE")!;
        var schema = "plugin_values_" + Guid.NewGuid().ToString("N");

        using (var server = new MySqlConnection(root)) {
            server.Execute($"CREATE DATABASE `{schema}` CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci");
        }

        try {
            var database = new BridgeDatabase(new MySqlConnectionStringBuilder(root) { Database = schema }.ConnectionString);

            using (var connection = database.Connection()) {
                connection.Execute("CREATE TABLE server_settings(`key` varchar(255) NOT NULL PRIMARY KEY, `value` text NOT NULL); CREATE TABLE server_locale(`key` varchar(255) NOT NULL PRIMARY KEY, `value` text DEFAULT NULL)");
                connection.Execute("INSERT INTO server_settings VALUES ('levels.old','7')");
            }

            var settings = new SettingsManager(database, NullLogger<SettingsManager>.Instance);
            var texts = new LanguageManager(database, NullLogger<LanguageManager>.Instance);
            await settings.Reload();
            await texts.Reload();
            var reloads = 0;
            settings.Reloaded += () => reloads++;

            Assert.Equal("5", settings.Ensure("levels.xp", "5"));
            Assert.Equal("5", settings.Ensure("levels.xp", "6"));
            Assert.Equal("7", settings.Ensure("levels.old", "1"));
            Assert.Equal("Hello", texts.Ensure("levels.hello", "Hello"));
            Assert.Equal("Hello", texts.TryGetValue("levels.hello"));

            using (var connection = database.Connection()) {
                connection.Execute("INSERT INTO server_locale VALUES ('levels.empty', NULL)");
            }

            await texts.Reload();
            Assert.Equal("Fallback", texts.Ensure("levels.empty", "Fallback"));
            Assert.Equal("5", settings.TryGetValue("levels.xp"));

            using (var connection = database.Connection()) {
                Assert.Equal("5", connection.QuerySingle<string>("SELECT `value` FROM server_settings WHERE `key`='levels.xp'"));
                Assert.Equal("Hello", connection.QuerySingle<string>("SELECT `value` FROM server_locale WHERE `key`='levels.hello'"));
                connection.Execute("UPDATE server_settings SET `value`='9' WHERE `key`='levels.xp'");
            }

            await settings.Reload();

            Assert.Equal(1, reloads);
            Assert.Equal("9", settings.Ensure("levels.xp", "5"));
        }
        finally {
            using var server = new MySqlConnection(root);
            server.Execute($"DROP DATABASE `{schema}`");
        }
    }

    private sealed class BridgeCommand(string key) : IChatCommand
    {
        public string Key => key;
        public string Parameters => "";
        public string Description => "";
        public void Execute(GameClient session, Room room, string[] parameters) { }
    }

    private sealed class BridgeValues : ISettingsManager, ILanguageManager
    {
        public Dictionary<string, string> Values { get; } = new();

        public event Action? Reloaded;

        public void RaiseReloaded() => Reloaded?.Invoke();

        public string TryGetValue(string value) => Values.GetValueOrDefault(value, "0");

        public string? GetOptionalValue(string key) => Values.GetValueOrDefault(key);

        public Task Reload() => Task.CompletedTask;

        public string Ensure(string key, string defaultValue)
        {
            Values.TryAdd(key, defaultValue);

            return Values[key];
        }
    }

    private sealed class BridgeDatabase(string connectionString) : IDatabase
    {
        public bool IsConnected() => true;

        public IDbConnection Connection() => new MySqlConnection(connectionString);
    }
}
