using System.Text.RegularExpressions;
using Dapper;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MySqlConnector;
using Plus.Database;
using Plus.Database.Migrator;
using Plus.HabboHotel.Campaigns;
using Plus.Plugin;
using Xunit;

namespace Plus.Tests;

public sealed class CampaignSchema : IDisposable
{
    private readonly string? _root = Environment.GetEnvironmentVariable("ROOM_COMPONENT_DATABASE");

    public CampaignSchema()
    {
        if (_root == null) {
            return;
        }

        Schema = "campaigns_" + Guid.NewGuid().ToString("N");
        Server().Execute($"CREATE DATABASE `{Schema}` CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci");
        using var connection = Open();

        foreach (var statement in SqlScript.Split(File.ReadAllText(HabbiconPacketTests.Repo("Database/FreshInstall.sql")))) {
            connection.Execute(statement);
        }
    }

    public string Schema { get; } = "";

    public string ConnectionString => new MySqlConnectionStringBuilder(_root!) { Database = Schema }.ConnectionString;

    public MySqlConnection Open()
    {
        var connection = new MySqlConnection(ConnectionString);
        connection.Open();

        return connection;
    }

    // The emulator's own database class, so the store reads rows with the emulator's connection options.
    public IDatabase Database()
    {
        var server = new MySqlConnectionStringBuilder(_root!);

        return new Plus.Database.Database(Options.Create(new DatabaseConfiguration
        {
            Hostname = server.Server,
            Port = server.Port,
            Username = server.UserID,
            Password = server.Password,
            Name = Schema,
            MaximumPoolSize = 10,
        }));
    }

    public MySqlConnection Server()
    {
        var connection = new MySqlConnection(new MySqlConnectionStringBuilder(_root!) { Database = "" }.ConnectionString);
        connection.Open();

        return connection;
    }

    public void Dispose()
    {
        if (_root != null) {
            using var server = Server();
            server.Execute($"DROP DATABASE IF EXISTS `{Schema}`");
        }
    }
}

public sealed class CampaignStoreDatabaseTests : IClassFixture<CampaignSchema>
{
    private const string Migration = "Database/Migrations/213_Campaigns.sql";
    private static readonly DateTimeOffset Now = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Start = new DateTimeOffset(2026, 12, 20, 18, 30, 0, TimeSpan.Zero).AddTicks(1234560);
    private static readonly DateTimeOffset End = new(2027, 1, 6, 23, 59, 0, TimeSpan.Zero);

    private readonly CampaignSchema _schema;
    private readonly CampaignStore _store;
    private readonly WarningLogger _logger = new();

    public CampaignStoreDatabaseTests(CampaignSchema schema)
    {
        _schema = schema;
        _store = new CampaignStore(schema.Database(), _logger);

        if (Environment.GetEnvironmentVariable("ROOM_COMPONENT_DATABASE") != null) {
            using var connection = schema.Open();
            connection.Execute("DELETE FROM reward_tracks; DELETE FROM quests; DELETE FROM campaigns; DELETE FROM campaign_audit; DROP TABLE IF EXISTS campaign_content_probe");
        }
    }

    [RoomComponentDatabaseFact]
    public async Task CreateStoresTheCampaignWithOneAuditRow()
    {
        var promo = new CampaignPromo("Christmas", "c_images/xmas.png", "habbopages/xmas");
        var result = await _store.Create(new(Code("xmas2026"), 0, "Christmas 2026", new(true, Start, End), promo), Campaign.HotelOwner, Audit("create", 5));

        Assert.True(result.Ok);
        var created = result.Campaign!;
        Assert.True(created.Id.Value > 0);
        Assert.Equal((1, 5, Now), (created.Revision, created.UpdatedBy, created.UpdatedAt));

        var loaded = Assert.Single(await _store.LoadAll());
        Assert.Equal(created, loaded);
        Assert.Equal(new CampaignWindow(true, Start, End), loaded.Window);
        Assert.Equal(TimeSpan.Zero, loaded.Window.StartsAt!.Value.Offset);
        Assert.Equal(promo, loaded.Promo);
        Assert.Equal(("Christmas 2026", Campaign.HotelOwner, CampaignContent.None), (loaded.Name, loaded.Owner, loaded.Contents));
        Assert.Equal([(created.Id.Value, (int?)5, "create", 1)], AuditRows());
    }

    [RoomComponentDatabaseFact]
    public async Task ATakenCodeAnswersWithTheStoredCampaign()
    {
        var first = (await _store.Create(Edit("xmas2026", new(false, null, null)), Campaign.HotelOwner, Audit("create", 5))).Campaign!;

        var second = await _store.Create(Edit("xmas2026", new(true, Start, End)), "plugin:battlepass", Audit("ensure", null));

        Assert.Equal(CampaignEditError.CodeTaken, second.Error);
        Assert.Equal(first, second.Campaign);
        Assert.Single(await _store.LoadAll());
        Assert.Single(AuditRows());
    }

    [RoomComponentDatabaseFact]
    public async Task OpenBoundsAndPluginOwnersLoadAsTheyWereSaved()
    {
        await _store.Create(Edit("battlepass_s1", new(true, null, null)), "plugin:battlepass", Audit("ensure", null));

        var loaded = Assert.Single(await _store.LoadAll());

        Assert.Equal(new CampaignWindow(true, null, null), loaded.Window);
        Assert.Equal(("plugin:battlepass", CampaignContent.Plugin, (int?)null), (loaded.Owner, loaded.Contents, loaded.UpdatedBy));
    }

    [RoomComponentDatabaseFact]
    public async Task ACampaignWithABadCodeIsSkippedWithAWarning()
    {
        await _store.Create(Edit("xmas2026", new(true, null, null)), Campaign.HotelOwner, Audit("create", 5));
        using var connection = _schema.Open();
        connection.Execute("INSERT INTO campaigns (id, code, name) VALUES (900, 'Bad-Code', 'Bad')");

        Assert.Equal("xmas2026", Assert.Single(await _store.LoadAll()).Code.Value);

        var warning = Assert.Single(_logger.Warnings);
        Assert.Contains("900", warning, StringComparison.Ordinal);
        Assert.Contains("Bad-Code", warning, StringComparison.Ordinal);
    }

    [RoomComponentDatabaseFact]
    public async Task ATrackWithoutItsCampaignIsLogged()
    {
        var campaign = (await _store.Create(Edit("xmas2026", new(true, null, null)), Campaign.HotelOwner, Audit("create", 5))).Campaign!;
        using var connection = _schema.Open();
        connection.Execute("INSERT INTO reward_tracks (id, campaign_id) VALUES ('kept', @id), ('lost', 901)", new { id = campaign.Id.Value });

        await _store.LoadAll();

        var warning = Assert.Single(_logger.Warnings);
        Assert.Contains("lost", warning, StringComparison.Ordinal);
        Assert.DoesNotContain("kept", warning, StringComparison.Ordinal);
    }

    [RoomComponentDatabaseFact]
    public async Task AWriteAnswersWithTheContentOfTheCampaign()
    {
        var created = (await _store.Create(Edit("xmas2026", new(true, null, null)), Campaign.HotelOwner, Audit("create", 5))).Campaign!;

        var changed = await _store.Change(created.Code, 1, Audit("content:quests", 5), null, async (campaign, transaction) =>
        {
            await transaction.Connection.ExecuteAsync("INSERT INTO quests (id, campaign_id) VALUES (73, @id)", new { id = campaign.Id.Value }, transaction.Transaction);

            return new ContentWriteOutcome(true);
        });

        Assert.Equal(CampaignContent.Quests, changed.Campaign!.Contents);
        Assert.Equal(Assert.Single(await _store.LoadAll()), changed.Campaign);
    }

    [RoomComponentDatabaseFact]
    public async Task AQuestWithoutItsCampaignIsLogged()
    {
        using var connection = _schema.Open();
        connection.Execute("INSERT INTO quests (id, campaign_id) VALUES (71, NULL), (72, 901)");

        await _store.LoadAll();

        var warning = Assert.Single(_logger.Warnings);
        Assert.Contains("72", warning, StringComparison.Ordinal);
        Assert.DoesNotContain("71", warning, StringComparison.Ordinal);
    }

    [RoomComponentDatabaseFact]
    public async Task AChangeBumpsTheRevisionAndAuditsIt()
    {
        var created = (await _store.Create(Edit("xmas2026", new(false, Start, End)), Campaign.HotelOwner, Audit("create", 5))).Campaign!;
        var prolonged = End.AddDays(7);

        var result = await _store.Change(created.Code, 1, Audit("schedule", 6),
            new(created.Code, 1, "Christmas", new(true, Start, prolonged), new("Gifts", "gifts.png", "")), null);

        Assert.True(result.Ok);
        var loaded = Assert.Single(await _store.LoadAll());
        Assert.Equal(result.Campaign, loaded);
        Assert.Equal((2, 6, "Christmas", new CampaignWindow(true, Start, prolonged), "Gifts"),
            (loaded.Revision, loaded.UpdatedBy, loaded.Name, loaded.Window, loaded.Promo.Title));
        Assert.Equal([(created.Id.Value, (int?)5, "create", 1), (created.Id.Value, (int?)6, "schedule", 2)], AuditRows());
    }

    [RoomComponentDatabaseFact]
    public async Task AStaleRevisionChangesNothing()
    {
        var created = (await _store.Create(Edit("xmas2026", new(false, Start, End)), Campaign.HotelOwner, Audit("create", 5))).Campaign!;
        Assert.True((await _store.Change(created.Code, 1, Audit("schedule", 5), null, null)).Ok);
        var stored = Assert.Single(await _store.LoadAll());

        var stale = await _store.Change(created.Code, 1, Audit("schedule", 6), Edit("xmas2026", new(true, null, null)), null);
        var missing = await _store.Change(Code("missing"), 1, Audit("schedule", 6), null, null);

        Assert.Equal((CampaignEditError.Conflict, stored), (stale.Error, stale.Campaign));
        Assert.Equal((CampaignEditError.NotFound, (Campaign?)null), (missing.Error, missing.Campaign));
        Assert.Equal(stored, Assert.Single(await _store.LoadAll()));
        Assert.Equal(2, AuditRows().Count);
    }

    [RoomComponentDatabaseFact]
    public async Task AContentWriteCommitsWithTheRevisionOrNotAtAll()
    {
        using (var connection = _schema.Open()) {
            connection.Execute("CREATE TABLE campaign_content_probe (campaign_id INT NOT NULL, note VARCHAR(20) NOT NULL)");
        }

        var created = (await _store.Create(Edit("dec26_games", new(true, null, End)), Campaign.HotelOwner, Audit("create", 5))).Campaign!;

        var written = await _store.Change(created.Code, 1, Audit("content:quests", 5), null, (campaign, transaction) =>
            Probe(campaign, transaction, "kept", new ContentWriteOutcome(true)));
        var refused = await _store.Change(created.Code, 2, Audit("content:quests", 5), null, (campaign, transaction) =>
            Probe(campaign, transaction, "rolled back", new ContentWriteOutcome(false, "Bad quest.")));

        Assert.True(written.Ok);
        Assert.Equal((CampaignEditError.ContentInvalid, "Bad quest."), (refused.Error, refused.Detail));
        Assert.Equal(2, Assert.Single(await _store.LoadAll()).Revision);
        Assert.Equal([(created.Id.Value, (int?)5, "create", 1), (created.Id.Value, (int?)5, "content:quests", 2)], AuditRows());

        using var check = _schema.Open();
        Assert.Equal([(created.Id.Value, "kept")], check.Query<(int, string)>("SELECT campaign_id, note FROM campaign_content_probe"));
    }

    [RoomComponentDatabaseFact]
    public async Task DeleteRemovesTheRowOnlyAtTheStoredRevision()
    {
        var created = (await _store.Create(Edit("xmas2026", new(false, null, null)), Campaign.HotelOwner, Audit("create", 5))).Campaign!;

        var stale = await _store.Delete(created.Code, 2, Audit("delete", 5), _ => true);
        Assert.Equal((CampaignEditError.Conflict, created), (stale.Error, stale.Campaign));
        Assert.Single(await _store.LoadAll());

        var deleted = await _store.Delete(created.Code, 1, Audit("delete", 6), _ => true);
        Assert.True(deleted.Ok);
        Assert.Empty(await _store.LoadAll());
        Assert.Equal([(created.Id.Value, (int?)5, "create", 1), (created.Id.Value, (int?)6, "delete", 1)], AuditRows());
        Assert.Equal(CampaignEditError.NotFound, (await _store.Delete(created.Code, 1, Audit("delete", 6), _ => true)).Error);
    }

    [RoomComponentDatabaseFact]
    public async Task DeleteAsksTheLockedRowWhoMayDeleteIt()
    {
        var created = (await _store.Create(Edit("battlepass_s1", new(true, null, null)), "plugin:battlepass", Audit("ensure", null))).Campaign!;
        Campaign? asked = null;

        var refused = await _store.Delete(created.Code, 1, Audit("delete", 5), stored =>
        {
            asked = stored;

            return false;
        });

        Assert.Equal((CampaignEditError.OwnedByPlugin, created), (refused.Error, refused.Campaign));
        Assert.Equal(created, asked);
        Assert.Single(await _store.LoadAll());
        Assert.Single(AuditRows());
    }

    [RoomComponentDatabaseFact]
    public async Task LockLiveAnswersFromTheRowItLocks()
    {
        var live = (await _store.Create(Edit("live", new(true, Now.AddDays(-1), Now.AddDays(1))), Campaign.HotelOwner, Audit("create", 5))).Campaign!;
        var ended = (await _store.Create(Edit("ended", new(true, null, Now)), Campaign.HotelOwner, Audit("create", 5))).Campaign!;
        var off = (await _store.Create(Edit("off", new(false, null, null)), Campaign.HotelOwner, Audit("create", 5))).Campaign!;

        using var claim = _schema.Open();
        using var transaction = claim.BeginTransaction();

        Assert.True(_store.LockLive(live.Id, Now, claim, transaction));
        Assert.False(_store.LockLive(ended.Id, Now, claim, transaction));
        Assert.False(_store.LockLive(off.Id, Now, claim, transaction));
        Assert.False(_store.LockLive(new CampaignId(int.MaxValue), Now, claim, transaction));

        using var staff = _schema.Open();
        var blocked = Assert.ThrowsAny<MySqlException>(() => staff.Execute("SELECT id FROM campaigns WHERE id = @id FOR UPDATE NOWAIT", new { id = live.Id.Value }));
        Assert.Contains("lock", blocked.Message, StringComparison.OrdinalIgnoreCase);

        transaction.Commit();
        Assert.Equal(live.Id.Value, staff.ExecuteScalar<int>("SELECT id FROM campaigns WHERE id = @id FOR UPDATE NOWAIT", new { id = live.Id.Value }));
    }

    [RoomComponentDatabaseFact]
    public async Task ARowWithoutAValidCodeIsNotLoaded()
    {
        using (var connection = _schema.Open()) {
            connection.Execute("INSERT INTO campaigns (code, name, enabled) VALUES ('Bad-Code', 'Typed by hand', 1)");
        }

        await _store.Create(Edit("xmas2026", new(true, null, null)), Campaign.HotelOwner, Audit("create", 5));

        Assert.Equal(["xmas2026"], (await _store.LoadAll()).Select(campaign => campaign.Code.Value));
    }

    [RoomComponentDatabaseFact]
    public void TheDatabaseRefusesAWindowThatEndsBeforeItStarts()
    {
        using var connection = _schema.Open();

        var refused = Assert.ThrowsAny<MySqlException>(() => connection.Execute(
            "INSERT INTO campaigns (code, name, enabled, starts_at, ends_at) VALUES ('backwards', 'Backwards', 1, '2026-12-31 00:00:00', '2026-12-01 00:00:00')"));

        Assert.Contains("campaign_window", refused.Message);
        Assert.Throws<MySqlException>(() => connection.Execute(
            "INSERT INTO campaigns (code, name, enabled, starts_at, ends_at) VALUES ('empty', 'Empty', 1, '2026-12-31 00:00:00', '2026-12-31 00:00:00')"));
        Assert.Equal(0, connection.ExecuteScalar<int>("SELECT COUNT(*) FROM campaigns"));
    }

    [RoomComponentDatabaseFact]
    public void TheMigrationRunsTwiceAndBuildsTheFreshInstallTables()
    {
        var migrated = "campaigns_migrated_" + Guid.NewGuid().ToString("N");
        using var server = _schema.Server();
        // A latin1 schema proves the migration sets the engine and character set itself.
        server.Execute($"CREATE DATABASE `{migrated}` CHARACTER SET latin1 COLLATE latin1_swedish_ci");

        try {
            using (var connection = new MySqlConnection(new MySqlConnectionStringBuilder(_schema.ConnectionString) { Database = migrated }.ConnectionString)) {
                connection.Execute("""
                    CREATE TABLE role_permissions (role_id INT NOT NULL, permission_key VARCHAR(191) CHARACTER SET ascii COLLATE ascii_bin NOT NULL, PRIMARY KEY (role_id, permission_key));
                    INSERT INTO role_permissions VALUES (8, 'command.update_quests'), (9, 'command.update_quests'), (9, 'command.update'), (3, 'command.update');
                    CREATE TABLE acl_permissions (`key` VARCHAR(191) CHARACTER SET ascii COLLATE ascii_bin NOT NULL, category VARCHAR(64) NOT NULL,
                        description VARCHAR(255) NOT NULL DEFAULT '', is_orphan TINYINT(1) NOT NULL DEFAULT 0, PRIMARY KEY (`key`));
                    """);
                var sql = File.ReadAllText(HabbiconPacketTests.Repo(Migration));
                connection.Execute(sql);
                connection.Execute(sql);

                Assert.Equal([8, 9], connection.Query<int>("SELECT role_id FROM role_permissions WHERE permission_key = 'command.update_campaigns' ORDER BY role_id"));
                Assert.Equal(("command", false), connection.QuerySingle<(string, bool)>("SELECT category, is_orphan FROM acl_permissions WHERE `key` = 'command.update_campaigns'"));
            }

            Assert.Equal(Tables(server, _schema.Schema), Tables(server, migrated));
            Assert.Equal(Columns(server, _schema.Schema), Columns(server, migrated));
            Assert.Equal(Checks(server, _schema.Schema), Checks(server, migrated));
            Assert.NotEmpty(Checks(server, migrated));
        }
        finally {
            server.Execute($"DROP DATABASE `{migrated}`");
        }
    }

    [Fact]
    public void TheFreshInstallGivesTheCampaignReloadToEveryRoleThatReloadsQuests()
    {
        var fresh = File.ReadAllText(HabbiconPacketTests.Repo("Database/FreshInstall.sql"));

        var quests = Regex.Matches(fresh, @"\((\d+),'command\.update_quests'\)").Select(match => match.Groups[1].Value).ToArray();
        var campaigns = Regex.Matches(fresh, @"\((\d+),'command\.update_campaigns'\)").Select(match => match.Groups[1].Value).ToArray();

        Assert.NotEmpty(quests);
        Assert.Equal(quests, campaigns);
        Assert.Matches(@"\('command\.update_campaigns','command','[^']+',0,0\)", fresh);
        Assert.Contains("CREATE TABLE `campaigns` (", fresh);
        Assert.Contains("CREATE TABLE `campaign_audit` (", fresh);
    }

    private static async Task<ContentWriteOutcome> Probe(Campaign campaign, CampaignTransaction transaction, string note, ContentWriteOutcome outcome)
    {
        await transaction.Connection.ExecuteAsync("INSERT INTO campaign_content_probe VALUES (@id, @note)", new { id = campaign.Id.Value, note }, transaction.Transaction);

        return outcome;
    }

    private List<(int CampaignId, int? UserId, string Action, int Revision)> AuditRows()
    {
        using var connection = _schema.Open();

        return connection.Query<(int, int?, string, int)>("SELECT campaign_id, user_id, action, revision FROM campaign_audit ORDER BY id").ToList();
    }

    private static string[] Tables(MySqlConnection server, string schema) => server.Query<string>(
        "SELECT CONCAT_WS('|', TABLE_NAME, ENGINE, TABLE_COLLATION) FROM information_schema.TABLES " +
        "WHERE TABLE_SCHEMA = @schema AND TABLE_NAME IN ('campaigns', 'campaign_audit') ORDER BY TABLE_NAME",
        new { schema }).ToArray();

    private static string[] Columns(MySqlConnection server, string schema) => server.Query<string>(
        "SELECT CONCAT_WS('|', TABLE_NAME, COLUMN_NAME, ORDINAL_POSITION, COLUMN_TYPE, IS_NULLABLE, IFNULL(COLUMN_DEFAULT, 'none'), CHARACTER_SET_NAME, COLLATION_NAME, EXTRA, COLUMN_KEY) " +
        "FROM information_schema.COLUMNS WHERE TABLE_SCHEMA = @schema AND TABLE_NAME IN ('campaigns', 'campaign_audit') ORDER BY TABLE_NAME, ORDINAL_POSITION",
        new { schema }).ToArray();

    private static string[] Checks(MySqlConnection server, string schema) => server.Query<string>(
        "SELECT CONCAT_WS('|', TABLE_NAME, CONSTRAINT_NAME, CHECK_CLAUSE) FROM information_schema.CHECK_CONSTRAINTS " +
        "WHERE CONSTRAINT_SCHEMA = @schema AND TABLE_NAME IN ('campaigns', 'campaign_audit') ORDER BY CONSTRAINT_NAME",
        new { schema }).ToArray();

    private static CampaignScheduleEdit Edit(string code, CampaignWindow window) => new(Code(code), 0, code, window, CampaignPromo.None);

    private static CampaignAudit Audit(string action, int? userId) => new(userId, action, "test", Now);

    private static CampaignCode Code(string text) => CampaignCode.TryParse(text, out var code) ? code : throw new ArgumentException(text);

    private sealed class WarningLogger : ILogger<CampaignStore>
    {
        public List<string> Warnings { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning) {
                Warnings.Add(formatter(state, exception));
            }
        }
    }
}
