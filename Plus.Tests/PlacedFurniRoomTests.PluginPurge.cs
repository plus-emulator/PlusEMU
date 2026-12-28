using System.Collections.Concurrent;
using System.Reflection;
using Dapper;
using Microsoft.Extensions.Logging.Abstractions;
using MySqlConnector;
using Plus.Communication.Packets.Outgoing;
using Plus.Communication.Packets.Outgoing.Catalog;
using Plus.Communication.Packets;
using Plus.Core.Language;
using Plus.Core.Settings;
using Plus.HabboHotel.Catalog;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.Plugins;
using Plus.HabboHotel.Items.Wired;
using Plus.HabboHotel.Items.Wired.Configuration;
using Plus.HabboHotel.Items.Wired.Plugins;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.Games.Football;
using Plus.Plugin.Protocol;
using Plus.Plugins;
using Plus.Plugins.Purge;
using Plus.Tests.Plugins;
using Xunit;

namespace Plus.Tests;

// What the running hotel forgets when the data of a plugin is deleted.
public partial class PlacedFurniRoomTests
{
    private HotelPluginEnvironment PurgeBridge(PluginRegistrations? registrations = null, IItemDataManager? items = null, ICatalogManager? catalog = null,
        IAccessControl? access = null, List<IServerPacket>? sent = null, ISettingsManager? settings = null, ILanguageManager? texts = null, PluginPurge? purge = null) =>
        new(HotelCommands(), new TestGameClientManager(_ => null, sent), settings ?? new BridgeValues(), texts ?? new BridgeValues(), NullLoggerFactory.Instance, access: access)
        {
            Registrations = registrations,
            Items = items,
            Catalog = catalog,
            Purge = purge,
            Rooms = Proxy<IRoomManager>((method, _) => method == nameof(IRoomManager.GetRooms) ? new List<Room> { _room } : throw new InvalidOperationException(method)),
        };

    [Fact]
    public void ForgottenBoxesInteractionsAndBallsBecomePlainFurniInLoadedRooms()
    {
        var store = new MemoryPluginRegistrationStore();
        var registrations = new PluginRegistrations(store);

        foreach (var id in new[] { "tpurge", "tpurge_two" }) {
            Assert.All(registrations.Register(id, [new($"{id}_box", WiredBoxKind.Effect, 1, 0, false, -1, WiredEditorWay.Existing, "wf_act_teleport_to", [])]).Outcomes, outcome => Assert.True(outcome.Accepted, outcome.Error));
            var (interactions, balls, _) = registrations.RegisterFurni(id, [new($"{id}_lamp", 1, 0, FurniHookStep.Use)], [new($"{id}_ball", 6, 1, 500, [], 1, 1, 1, 2, 2000)]);
            Assert.All(interactions.Concat(balls), outcome => Assert.True(outcome.Accepted, outcome.Error));
        }

        try {
            PluginGate();
            var (box, ball) = (PurgeFurni(260, "tpurge_box", 1, 3), PurgeFurni(261, "tpurge_ball", 2, 3));
            var (otherBox, otherBall) = (PurgeFurni(262, "tpurge_two_box", 1, 2), PurgeFurni(263, "tpurge_two_ball", 2, 2));
            // A reload of the furniture gives other definition objects than those of the placed furni.
            var loaded = new[] { box, ball, otherBox, otherBall }.Select((item, index) => new ItemDefinition
            {
                Id = (uint)index + 1,
                ItemName = "plugin_furni",
                InteractionName = item.Definition.InteractionName,
                InteractionType = item.Definition.InteractionType,
            }).ToDictionary(definition => definition.Id);
            var bridge = PurgeBridge(registrations, Proxy<IItemDataManager>((method, _) => method == "get_Items" ? loaded : throw new InvalidOperationException(method)));
            Assert.True(_room.GetWired().TryGet(box.Id, out _));
            Assert.Equal([ball.Id, otherBall.Id], PlacedBalls());

            ((IPluginEnvironment)bridge).ForgetRegistrations("tpurge");

            Assert.Equal((InteractionType.None, InteractionType.None), (box.Definition.InteractionType, ball.Definition.InteractionType));
            Assert.Equal([InteractionType.None, InteractionType.None, InteractionType.WiredEffect, InteractionType.Football], loaded.Values.Select(definition => definition.InteractionType));
            Assert.False(_room.GetWired().TryGet(box.Id, out _));
            Assert.True(_room.GetWired().TryGet(otherBox.Id, out _));
            Assert.Equal([otherBall.Id], PlacedBalls());
            Assert.False(WiredBoxRegistry.TryGetPlugin("tpurge_box", out _));
            Assert.False(PluginFurni.TryGetBall("tpurge_ball", out _));
            Assert.True(WiredBoxRegistry.TryGetPlugin("tpurge_two_box", out _));
            Assert.All(store.Load(), row => Assert.Equal("tpurge_two", row.PluginId));
            Assert.Equal(3, store.Load().Count);
        }
        finally {
            registrations.Forget("tpurge");
            registrations.Forget("tpurge_two");
        }
    }

    private Item PurgeFurni(uint id, string interaction, int x, int y)
    {
        var item = Furni(id, InteractionType.None, WiredBoxType.None);
        item.Definition.ItemName = "plugin_furni";
        item.Definition.InteractionName = interaction;
        Assert.Equal(1, ItemDataManager.RefreshInteractions([item.Definition], [interaction]));
        Assert.True(_room.GetRoomItemHandler().SetFloorItem(null!, item, x, y, 0, true, false, false));

        if (item.Definition.InteractionType == InteractionType.Football) {
            _room.GetSoccer().AddBall(item);
        }
        else {
            _room.GetWired().LoadPluginBoxes([interaction]);
        }

        return item;
    }

    private IEnumerable<uint> PlacedBalls() => ((ConcurrentDictionary<uint, Item>)typeof(Soccer).GetField("_balls", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(_room.GetSoccer())!).Keys.Order();

    [Fact]
    public void ADeletedFurnitureRowLeavesTheLoadedDefinitions()
    {
        var items = new ItemDataManager(NullLogger<ItemDataManager>.Instance, null!);
        items.Items[31] = new() { Id = 31, ItemName = "tpurge_lamp", SpriteId = 8 };
        items.Items[32] = new() { Id = 32, ItemName = "tpurge_two_lamp", SpriteId = 9 };

        ((IPluginEnvironment)PurgeBridge(items: items)).FurnitureRemoved([31]);

        Assert.Equal([32u], items.Items.Keys);
    }

    [Fact]
    public void AChangedCatalogueIsReadAgainAndToldToTheClients()
    {
        var reads = 0;
        var sent = new List<IServerPacket>();
        var catalog = Proxy<ICatalogManager>((method, _) =>
        {
            Assert.Equal(nameof(ICatalogManager.Init), method);
            Assert.Empty(sent);
            reads++;

            return Task.CompletedTask;
        });

        ((IPluginEnvironment)PurgeBridge(catalog: catalog, sent: sent)).CatalogChanged();

        Assert.Equal(1, reads);
        Assert.IsType<CatalogUpdatedComposer>(Assert.Single(sent));
    }

    [Fact]
    public void TheHotelForgetsThePermissionKeysBeforeTheirRowsGoAndReadsTheRightsAgain()
    {
        var steps = new List<string>();
        var access = Proxy<IAccessControl>((method, args) =>
        {
            if (method is "RegisterKeys" or "Reload") {
                steps.Add(method == "Reload" ? "reload" : $"{args[0]} has {((IReadOnlyCollection<PermissionDefinition>)args[1]!).Count} keys");
            }

            return null;
        });

        ((IPluginEnvironment)PurgeBridge(access: access)).ForgetKeys("tpurge", () => steps.Add("delete"));

        Assert.Equal(["plugin:tpurge has 0 keys", "delete", "reload"], steps);
    }

    /// <summary>The first thing of a step is deleted, the second one fails. The next try is only about the second one.</summary>
    [FoundationSchemaDatabaseFact]
    public async Task AStepThatFailsHalfwayLeavesNothingInTheMemoryOfTheHotel()
    {
        var clock = PurgeHotel.Clock();
        await using var hotel = new PurgeHotel("off", clock);
        var settings = new SettingsManager(hotel.Data.Database, NullLogger<SettingsManager>.Instance);
        var texts = new LanguageManager(hotel.Data.Database, NullLogger<LanguageManager>.Instance);
        var items = new ItemDataManager(NullLogger<ItemDataManager>.Instance, hotel.Data.Database);
        var bridge = PurgeBridge(items: items, settings: settings, texts: texts, purge: hotel.Purge);

        foreach (var key in new[] { "echo.first", "echo.second" }) {
            bridge.EnsureSetting(key, "5");
            bridge.EnsureText(key, "Hello");
            hotel.Furniture(key.Replace('.', '_'));
        }

        hotel.Furniture("chair", install: null, sprite: 7);
        items.Init();
        Assert.Equal(3, items.Items.Count);
        hotel.Refuse("furniture", "OLD.item_name = 'echo_second'");
        hotel.Refuse("server_settings", "OLD.`key` = 'plugin.echo.second'");
        await using var manager = new PluginManager(hotel.Hotel.Harness.Options, hotel.Hotel.Fake!, bridge, NullLogger.Instance, clock);
        await manager.StartAsync();
        var code = System.Text.Json.JsonSerializer.Deserialize<System.Text.Json.JsonElement>(await manager.PlanPurgeAsync("echo", PurgeHotel.Install, "r1")).Text("code")!;
        await manager.RunPurgeAsync("echo", "r1", code);

        foreach (var (step, table) in new[] { ("furniture", "furniture"), ("setting", "server_settings") }) {
            await PluginHarness.Until(() => Status() is var status && status.Text("reasonCode") == "purge_step_failed" && status.Text("step") == step, $"the step {step} fails");
            hotel.Allow(table);
            clock.Advance(TimeSpan.FromMinutes(1));
        }

        await PluginHarness.Until(() =>
        {
            clock.Advance(TimeSpan.FromMinutes(1));

            return Status().Text("result") == "done";
        }, "the purge ends");
        Assert.Equal(["chair"], items.Items.Values.Select(item => item.ItemName));
        Assert.Null(settings.GetOptionalValue("plugin.echo.first"));
        Assert.Null(settings.GetOptionalValue("plugin.echo.second"));

        // The next installation starts with its own defaults, and they are in the database.
        Assert.Equal("9", bridge.EnsureSetting("echo.first", "9"));
        Assert.Equal("9", hotel.Data.Read<string>("SELECT `value` FROM server_settings WHERE `key` = 'plugin.echo.first'"));

        System.Text.Json.JsonElement Status() => System.Text.Json.JsonSerializer.Deserialize<System.Text.Json.JsonElement>(manager.PurgeStatusAsync("echo", "r1", 1).Result);
    }

    [RoomComponentDatabaseFact]
    public async Task AReloadAfterThePurgeDoesNotWriteTheSettingsAndTextsAgain()
    {
        var root = Environment.GetEnvironmentVariable("ROOM_COMPONENT_DATABASE")!;
        var schema = "plugin_forget_" + Guid.NewGuid().ToString("N");

        using (var server = new MySqlConnection(root)) {
            server.Execute($"CREATE DATABASE `{schema}` CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci");
        }

        try {
            var database = new BridgeDatabase(new MySqlConnectionStringBuilder(root) { Database = schema }.ConnectionString);
            using var connection = database.Connection();
            connection.Execute("CREATE TABLE server_settings(`key` varchar(255) NOT NULL PRIMARY KEY, `value` text NOT NULL); CREATE TABLE server_locale(`key` varchar(255) NOT NULL PRIMARY KEY, `value` text DEFAULT NULL)");
            var settings = new SettingsManager(database, NullLogger<SettingsManager>.Instance);
            var texts = new LanguageManager(database, NullLogger<LanguageManager>.Instance);
            var bridge = PurgeBridge(settings: settings, texts: texts);

            foreach (var id in new[] { "tpurge", "tpurge_two" }) {
                bridge.EnsureSetting(id + ".max", "5");
                bridge.EnsureText(id + ".hello", "Hello");
            }

            using var began = new ManualResetEventSlim();
            using var goOn = new ManualResetEventSlim();
            var purge = Task.Run(() => ((IPluginEnvironment)bridge).ForgetValues("tpurge", () =>
            {
                using var own = database.Connection();
                own.Execute("DELETE FROM server_settings WHERE `key` = 'plugin.tpurge.max'; DELETE FROM server_locale WHERE `key` = 'plugin.tpurge.hello'");
                began.Set();
                goOn.Wait(TimeSpan.FromSeconds(30));

                return ["plugin.tpurge.max", "plugin.tpurge.hello"];
            }));
            Assert.True(began.Wait(TimeSpan.FromSeconds(30)));
            var reloads = Task.WhenAll(Task.Run(settings.Reload), Task.Run(texts.Reload));
            await Task.Delay(200);
            goOn.Set();
            await Task.WhenAll(purge, reloads).WaitAsync(TimeSpan.FromSeconds(30));
            await settings.Reload();
            await texts.Reload();

            Assert.Equal(["plugin.tpurge_two.max"], connection.Query<string>("SELECT `key` FROM server_settings"));
            Assert.Equal(["plugin.tpurge_two.hello"], connection.Query<string>("SELECT `key` FROM server_locale"));
            Assert.Null(settings.GetOptionalValue("plugin.tpurge.max"));

            // The next installation starts with its own defaults.
            Assert.Equal("9", bridge.EnsureSetting("tpurge.max", "9"));
            Assert.Equal("Bye", bridge.EnsureText("tpurge.hello", "Bye"));
        }
        finally {
            using var server = new MySqlConnection(root);
            server.Execute($"DROP DATABASE `{schema}`");
        }
    }
}
