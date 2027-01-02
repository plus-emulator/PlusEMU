using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Plus.Plugins;
using Plus.Plugins.Purge;
using Xunit;

namespace Plus.Tests.Plugins;

/// <summary>A hotel with a real database and fake plugin processes. The marketplace plugin <c>echo</c> has the installation number 3.</summary>
internal sealed class PurgeHotel : IAsyncDisposable
{
    public const int Install = 3;

    public PurgeHotel(string state = "on", TimeProvider? clock = null)
    {
        Hotel = new MarketplaceHotel(clock: clock).Install("echo", state, Install);
        Hotel.Harness.Hotel.Purge = new(Data.Database);
        Hotel.Harness.Hotel.Registrations = new(new PluginRegistrationStore(Data.Database, NullLogger<PluginRegistrationStore>.Instance));
        Hotel.Harness.Hotel.Database = new Plus.Plugins.Storage.PluginStorage(Data.Configuration, Microsoft.Extensions.Options.Options.Create(Hotel.Harness.Options), NullLogger<Plus.Plugins.Storage.PluginStorage>.Instance, Hotel.Harness.Clock);
    }

    public PluginTestDatabase Data { get; } = PluginTestDatabase.WholeHotel();
    public MarketplaceHotel Hotel { get; }
    public PluginPurge Purge => Hotel.Harness.Hotel.Purge!;

    public async Task<PurgeHotel> Started()
    {
        await Hotel.Started();

        return this;
    }

    public Task<JsonElement> Ask(params string[] words) => Hotel.Ask(["purge", "echo", .. words]);

    /// <summary>Plans and starts a purge, and returns the answer to the start.</summary>
    public async Task<JsonElement> Run(string removal = "r1")
    {
        var plan = await Ask("plan", Install.ToString(), removal);
        Assert.Equal(("planned", ""), (plan.Text("result"), plan.Text("reasonCode")));

        return await Ask("run", removal, plan.Text("code")!);
    }

    /// <summary>Asks for the status until the purge is over. A clock of the test goes on by a minute each time, so a step that waits is tried again.</summary>
    public async Task<JsonElement> Over(string removal = "r1")
    {
        var status = await Ask("status", removal);
        await PluginHarness.Until(() =>
        {
            (Hotel.Harness.Clock as FakeTimeProvider)?.Advance(TimeSpan.FromMinutes(1));

            return (status = Ask("status", removal).Result).Text("result") != "running";
        }, "the purge is over");

        return status;
    }

    /// <summary>Gives the purge a database that ends a question after one second when the purge names no other limit.</summary>
    public void Hurry() => Hotel.Harness.Hotel.Purge = new(new HabbiconDatabaseTests.TestDatabase(Data.ConnectionString + ";Default Command Timeout=1"));

    /// <summary>Nobody can read a table for a while, as when a count takes long.</summary>
    public Task Lock(string table, int milliseconds)
    {
        var connection = Data.Open();
        Dapper.SqlMapper.Execute(connection, $"LOCK TABLES `{table}` WRITE");

        return Task.Run(async () =>
        {
            await Task.Delay(milliseconds);
            Dapper.SqlMapper.Execute(connection, "UNLOCK TABLES");
            await connection.DisposeAsync();
        });
    }

    public static FakeTimeProvider Clock() => new(new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));

    /// <summary>Makes one place of the purge fail each time. Returns how often the purge came there.</summary>
    public Func<int> FailAt(string place, int times = int.MaxValue)
    {
        var tries = 0;
        Purge.Checkpoint = at =>
        {
            if (at == place && Interlocked.Increment(ref tries) <= times) {
                throw new InvalidOperationException("On purpose.");
            }
        };

        return () => Volatile.Read(ref tries);
    }

    /// <summary>Makes the database refuse to delete the rows that fit.</summary>
    public void Refuse(string table, string which) => Data.Run($"CREATE TRIGGER refuse_{table} BEFORE DELETE ON {table} FOR EACH ROW BEGIN IF {which} THEN SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'On purpose.'; END IF; END");

    public void Allow(string table) => Data.Run($"DROP TRIGGER refuse_{table}");

    /// <summary>What a purge moved aside and did not delete.</summary>
    public IReadOnlyList<string> Aside() => new[] { "", ".data", ".staging" }.Select(folder => Path.Combine(Hotel.Harness.Root, folder)).Where(Directory.Exists)
        .SelectMany(folder => Directory.GetDirectories(folder, ".purge-*")).Select(folder => Path.GetRelativePath(Hotel.Harness.Root, folder)).ToList();

    /// <summary>Stops the purge at a place, as an emulator that ends there does. Its thread never goes on.</summary>
    public PurgeStop StopAt(string place)
    {
        var stop = new PurgeStop(place);
        Purge.Checkpoint = stop.Reached;

        return stop;
    }

    /// <summary>Starts another emulator on the same folder and database. The one before it does nothing any more.</summary>
    public async Task StartAnother()
    {
        Hotel.Harness.Hotel.Purge = new(Data.Database);
        await Hotel.Harness.NewManager().StartAsync();
    }

    /// <summary>Adds a furniture row and, with an installation number, the record of who made it.</summary>
    public long Furniture(string name, long? install = Install, string plugin = "echo", int sprite = PluginFurnitureRows.FirstSpriteId, string interaction = "default", string type = "s")
    {
        Data.Run("INSERT INTO furniture (item_name, public_name, type, sprite_id, interaction_type) VALUES (@name, @name, @type, @sprite, @interaction)", new { name, type, sprite, interaction });
        var id = Data.Read<long>("SELECT MAX(id) FROM furniture");

        if (install != null) {
            Record("furniture", id, name, install.Value, plugin);
        }

        return id;
    }

    public void Record(string kind, long target, string name, long install = Install, string plugin = "echo") =>
        Data.Run("INSERT INTO plugin_records (kind, target_id, name, plugin_id, install, made_at) VALUES (@kind, @target, @name, @plugin, @install, UTC_TIMESTAMP())", new { kind, target, name, plugin, install });

    /// <summary>A key that the plugin registered, as the hotel has it.</summary>
    public void Key(string key, string plugin = "echo") => Data.Run("INSERT IGNORE INTO acl_permissions (`key`, category) VALUES (@key, @plugin); INSERT INTO plugin_permission_keys (`key`, plugin_id, first_seen, last_seen) VALUES (@key, @plugin, NOW(), NOW())", new { key, plugin });

    /// <summary>Gives a plugin one of each thing that its id is proof for.</summary>
    public void FillFor(string plugin, int players = 2)
    {
        Data.Run($"CREATE TABLE `plg_{plugin}_visits` (PlayerId int NOT NULL PRIMARY KEY, Visits int NOT NULL); CREATE TABLE `plg_{plugin}_log` (Id int NOT NULL AUTO_INCREMENT PRIMARY KEY, Text varchar(20) NOT NULL)");
        Data.Run($"INSERT INTO `plg_{plugin}_visits` SELECT seq, 1 FROM seq_1_to_{players}; INSERT INTO `plg_{plugin}_log` (Text) VALUES ('a'), ('b'), ('c')");
        Data.Loose("""
            INSERT INTO server_settings (`key`, `value`) VALUES (@setting, '5');
            INSERT INTO server_locale (`key`, `value`) VALUES (@text, 'Hello');
            INSERT INTO acl_permissions (`key`, category) VALUES (@right, @plugin);
            INSERT INTO plugin_permission_keys (`key`, plugin_id, first_seen, last_seen) VALUES (@right, @plugin, NOW(), NOW());
            INSERT INTO role_permissions (role_id, permission_key) VALUES (1, @right), (2, @right);
            INSERT INTO role_limits (role_id, limit_key, value) VALUES (1, @right, 7);
            INSERT INTO user_permissions (user_id, permission_key, effect) VALUES (42, @right, 'grant');
            INSERT INTO plugin_once_keys (plugin_id, key_hash, keep_forever, created_at) VALUES (@plugin, REPEAT('a', 32), 0, NOW()), (@plugin, REPEAT('b', 32), 1, NOW());
            INSERT INTO plugin_storage_state (plugin_id, last_event, whole_event) VALUES (@plugin, 70, 60);
            INSERT INTO plugin_registrations (name, plugin_id, kind, definition, first_seen, last_seen) VALUES (@box, @plugin, 'effect', '{}', NOW(), NOW()), (@ball, @plugin, 'ball', '{}', NOW(), NOW());
            """, new { plugin, setting = $"plugin.{plugin}.limit", text = $"plugin.{plugin}.hello", right = $"{plugin}.use", box = plugin + "_box", ball = plugin + "_ball" });
    }

    /// <summary>What the database still has of a plugin, one word per place.</summary>
    public IReadOnlyList<string> LeftOf(string plugin) =>
    [
        .. Data.List<string>("SELECT TABLE_NAME FROM information_schema.TABLES WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME LIKE 'plg%'").Where(table => table.StartsWith($"plg_{plugin}_", StringComparison.Ordinal)).Order(StringComparer.Ordinal),
        .. Data.List<string>("""
            SELECT 'setting' FROM server_settings WHERE `key` = @setting UNION ALL SELECT 'text' FROM server_locale WHERE `key` = @text
            UNION ALL SELECT 'key' FROM acl_permissions WHERE `key` = @right UNION ALL SELECT 'rank right' FROM role_permissions WHERE permission_key = @right
            UNION ALL SELECT 'rank limit' FROM role_limits WHERE limit_key = @right UNION ALL SELECT 'player right' FROM user_permissions WHERE permission_key = @right
            UNION ALL SELECT 'once key' FROM plugin_once_keys WHERE plugin_id = @plugin UNION ALL SELECT 'state' FROM plugin_storage_state WHERE plugin_id = @plugin
            UNION ALL SELECT 'registration' FROM plugin_registrations WHERE plugin_id = @plugin UNION ALL SELECT 'key record' FROM plugin_permission_keys WHERE plugin_id = @plugin
            """, new { plugin, setting = $"plugin.{plugin}.limit", text = $"plugin.{plugin}.hello", right = $"{plugin}.use" }),
    ];

    public async ValueTask DisposeAsync()
    {
        await Hotel.DisposeAsync();
        Data.Dispose();
    }
}

/// <summary>A place where a purge stands still.</summary>
internal sealed class PurgeStop(string place)
{
    private readonly ManualResetEventSlim _go = new();
    private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task IsThere => _reached.Task.WaitAsync(TimeSpan.FromSeconds(20));

    public void Reached(string at)
    {
        if (at == place && _reached.TrySetResult()) {
            _go.Wait();
        }
    }

    public void GoOn() => _go.Set();
}

internal static class PurgeFields
{
    public static long Total(this JsonElement answer, string name) => answer.GetProperty("totals").GetProperty(name).GetInt64();

    public static JsonElement[] Items(this JsonElement answer) => answer.GetProperty("items").EnumerateArray().ToArray();

    public static JsonElement Item(this JsonElement answer, string kind, string name) => answer.Items().Single(item => item.Text("kind") == kind && item.Text("name") == name);

    /// <summary>What still uses an item, as one word per use.</summary>
    public static string Uses(this JsonElement item) => string.Join(", ", item.GetProperty("uses").EnumerateArray().Select(use => $"{use.Text("what")} {use.GetProperty("count").GetInt64()}"));
}
