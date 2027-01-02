using System.Data;
using System.Globalization;
using System.Text.RegularExpressions;
using Dapper;
using MySqlConnector;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Quests;
using Plus.Plugins.Storage;

namespace Plus.Plugins.Purge;

internal sealed partial class PluginPurge
{
    /// <summary>Counts what belongs to a plugin and what points at it. It changes nothing.</summary>
    /// <param name="folders">What the plugin has on the disk.</param>
    /// <param name="countPlayers">False when nobody reads the number of players.</param>
    public async Task<(IReadOnlyList<PurgeItem> Items, PurgeTotals Totals)> SurveyAsync(PluginInstallation plugin, IReadOnlyList<PurgeItem> folders, bool countPlayers = true)
    {
        using var connection = _database.Connection();
        connection.Open();

        var offers = await OffersAsync(connection, plugin);
        var pages = await PagesAsync(connection, plugin, offers);
        var furniture = await FurnitureAsync(connection, plugin, Targets(offers));
        var keys = await KeysAsync(connection, plugin, Targets(pages));
        var tables = await TablesAsync(connection, plugin.Id);
        var registrations = await RegistrationsAsync(connection, plugin.Id);
        var items = offers.Concat(pages).Concat(furniture)
            .Concat(await ValuesAsync(connection, "server_settings", PurgeKind.Setting, plugin.Id))
            .Concat(await ValuesAsync(connection, "server_locale", PurgeKind.Text, plugin.Id))
            .Concat(keys)
            .Concat(await CountedAsync(connection, PurgeKind.OnceKeys, "plugin_once_keys", plugin.Id))
            .Concat(tables).Concat(folders)
            .Concat(await ResourcesAsync(connection, plugin.Id))
            .Concat(registrations)
            .Concat(await CountedAsync(connection, PurgeKind.SavedEvent, "plugin_storage_state", plugin.Id))
            .ToList();

        var players = countPlayers ? await PlayersAsync(tables) : 0;

        return (items, Count(items) with
        {
            Players = players ?? 0,
            PlayersUnknown = players == null,
            Furni = await FurniThatStayAsync(connection, furniture, registrations),
        });
    }

    private static long[] Targets(IEnumerable<PurgeItem> items) => items.Where(item => item.Goes).Select(item => item.Target).ToArray();

    private static PurgeTotals Count(IReadOnlyList<PurgeItem> items)
    {
        var going = items.Where(item => item.Goes).ToLookup(item => item.Kind);
        var kept = items.Where(item => !item.Goes).ToLookup(item => item.Kind);
        long Uses(string what) => going[PurgeKind.PermissionKey].SelectMany(key => key.Uses).Where(use => use.What == what).Sum(use => use.Count);

        return new()
        {
            Tables = going[PurgeKind.Table].Count(),
            Rows = going[PurgeKind.Table].Sum(table => table.Count),
            Settings = going[PurgeKind.Setting].Count(),
            Texts = going[PurgeKind.Text].Count(),
            Keys = going[PurgeKind.PermissionKey].Count(),
            RankRights = Uses(OfRanks),
            PlayerRights = Uses(OfPlayers),
            RankLimits = Uses(OfLimits),
            OnceKeys = going[PurgeKind.OnceKeys].Sum(keys => keys.Count),
            Furniture = going[PurgeKind.Furniture].Count(),
            Catalog = going[PurgeKind.CatalogOffer].Count() + going[PurgeKind.CatalogPage].Count(),
            WiredBoxes = going[PurgeKind.WiredBox].Count(),
            Interactions = going[PurgeKind.Interaction].Count(),
            Balls = going[PurgeKind.Ball].Count(),
            Folders = going[PurgeKind.Folder].Count(),
            KeptFurniture = kept[PurgeKind.Furniture].Count(),
            KeptKeys = kept[PurgeKind.PermissionKey].Count(),
            KeptOther = items.Count(item => !item.Goes && item.Kind is not (PurgeKind.Furniture or PurgeKind.PermissionKey)),
        };
    }

    /// <summary>An offer stays when the hotel shows it somewhere else than on the pages of the plugin.</summary>
    private static async Task<List<PurgeItem>> OffersAsync(IDbConnection connection, PluginInstallation plugin)
    {
        var foreignKeys = await ForeignKeysAsync(connection, "catalog_offers");
        var offers = new List<PurgeItem>();

        foreach (var row in await CatalogRowsAsync(connection, null, plugin, PurgeKind.CatalogOffer)) {
            var uses = await UsesOfOfferAsync(connection, null, plugin, row.Id, foreignKeys);
            offers.Add(new(PurgeKind.CatalogOffer, row.Recorded) { Target = row.Id, Keep = WhyKept(plugin, row) ?? InUse(uses)?.Why ?? PluginReason.None, Uses = uses });
        }

        return offers;
    }

    /// <summary>The offers or the pages on record for the plugin, with the name that each one has now.</summary>
    private static async Task<IEnumerable<CatalogRow>> CatalogRowsAsync(IDbConnection connection, IDbTransaction? transaction, PluginInstallation plugin, PurgeKind kind, long? only = null)
    {
        var (table, name) = CatalogTable(kind);

        return await connection.QueryAsync<CatalogRow>($"SELECT record.target_id AS Id, record.name AS Recorded, record.install AS Install, record.is_released AS IsReleased, entry.`{name}` AS Name FROM plugin_records record "
            + $"JOIN `{table}` entry ON entry.id = record.target_id WHERE record.kind = @kind AND record.plugin_id = @Id AND (@only IS NULL OR record.target_id = @only) ORDER BY record.target_id",
            new { kind = PurgeItem.Word(kind), plugin.Id, only }, transaction);
    }

    private static (string Table, string Name) CatalogTable(PurgeKind kind) => kind == PurgeKind.CatalogOffer ? ("catalog_offers", "localization_key") : ("catalog_pages", "caption");

    private static PluginReason? WhyKept(PluginInstallation plugin, CatalogRow row) =>
        MadeBy(plugin, row.Install, row.IsReleased) is { Code: not ReasonCode.None } other ? other : row.Name != row.Recorded ? OtherName : null;

    private static Task<List<PurgeUse>> UsesOfOfferAsync(IDbConnection connection, IDbTransaction? transaction, PluginInstallation plugin, long offer, List<(string Table, string Column)> foreignKeys) =>
        UsesAsync(connection, transaction, foreignKeys.Where(key => key.Table is not ("catalog_offer_products" or "catalog_page_offers")).Select(key => (WhatPoints(key.Table), CountOf(key, "@offer"))).Concat(
        [
            ("catalog_pages", "SELECT COUNT(*) FROM catalog_page_offers WHERE offer_id = @offer AND page_id NOT IN (SELECT target_id FROM plugin_records WHERE kind = 'catalog_page' AND plugin_id = @Id)"),
            ("catalog_promotions", "SELECT COUNT(*) FROM catalog_promotions WHERE item_type = 1 AND offer_id = @offer"),
        ]), new { offer, plugin.Id });

    private static string CountOf((string Table, string Column) key, string value) => $"SELECT COUNT(*) FROM `{key.Table.Replace("`", "``")}` WHERE `{key.Column.Replace("`", "``")}` = {value}";

    /// <summary>A page stays when an offer or a page that does not go is on it.</summary>
    private static async Task<List<PurgeItem>> PagesAsync(IDbConnection connection, PluginInstallation plugin, List<PurgeItem> offers)
    {
        var pages = (await CatalogRowsAsync(connection, null, plugin, PurgeKind.CatalogPage))
            .Select(page => new PurgeItem(PurgeKind.CatalogPage, page.Recorded) { Target = page.Id, Keep = WhyKept(plugin, page) ?? PluginReason.None }).ToList();
        bool changed;

        do {
            changed = false;

            for (var i = 0; i < pages.Count; i++) {
                if (pages[i].Goes && InUse(await UsesOfPageAsync(connection, null, pages[i].Target, Targets(offers), Targets(pages))) is { } uses) {
                    pages[i] = pages[i] with { Keep = uses.Why, Uses = uses.Uses };
                    changed = true;
                }
            }
        }
        while (changed);

        return pages;
    }

    private static async Task<List<PurgeUse>> UsesOfPageAsync(IDbConnection connection, IDbTransaction? transaction, long page, long[] goingOffers, long[] goingPages) => await UsesAsync(connection, transaction,
    [
        ("catalog_offers", "SELECT COUNT(*) FROM catalog_page_offers WHERE page_id = @page AND offer_id NOT IN @goingOffers"),
        ("catalog_pages", "SELECT COUNT(*) FROM catalog_pages WHERE parent_id = @page AND id NOT IN @goingPages"),
    ], new { page, goingOffers, goingPages });

    private static readonly PluginReason OtherName = new(ReasonCode.ChangedSince, "Kept, the row does not have the name that the plugin gave it.");

    /// <param name="released">True when a purge of this id had to keep the row. No installation has it any more.</param>
    private static PluginReason MadeBy(PluginInstallation plugin, long install, bool released) =>
        plugin.Install > 0 && (released || plugin.Install == install) ? PluginReason.None : new(ReasonCode.RecordOtherInstallation, "Kept, another installation of the plugin made it.");

    private static (PluginReason Why, List<PurgeUse> Uses)? InUse(List<PurgeUse> uses) =>
        uses.Count == 0 ? null : (new(ReasonCode.InUse, $"Still in use: {string.Join(", ", uses.Select(use => $"{use.Count} {use.What.Replace('_', ' ')}"))}."), uses);

    /// <summary>Runs one count per use and leaves out what is not used.</summary>
    private static async Task<List<PurgeUse>> UsesAsync(IDbConnection connection, IDbTransaction? transaction, IEnumerable<(string What, string Sql)> counts, object values)
    {
        var uses = new List<PurgeUse>();

        foreach (var group in counts.GroupBy(count => count.What)) {
            var total = 0L;

            foreach (var (_, sql) in group) {
                total += await connection.ExecuteScalarAsync<long>(sql, values, transaction, SecondsForATable);
            }

            if (total > 0) {
                uses.Add(new(group.Key, total));
            }
        }

        return uses;
    }

    [GeneratedRegex(@"^[a-z][a-z0-9_]{0,23}\z")]
    private static partial Regex TableNameRule();

    /// <summary>The tables of a plugin by their exact names. An id has no underscore, so the part up to the second one names one plugin only.</summary>
    private static async Task<List<string>> TableNamesAsync(IDbConnection connection, string plugin)
    {
        var prefix = $"plg_{plugin}_";
        var names = await connection.QueryAsync<string>("SELECT TABLE_NAME FROM information_schema.TABLES WHERE TABLE_SCHEMA = DATABASE() AND TABLE_TYPE = 'BASE TABLE'");

        return names.Where(name => name.StartsWith(prefix, StringComparison.Ordinal) && TableNameRule().IsMatch(name[prefix.Length..])).Order(StringComparer.Ordinal).ToList();
    }

    private static async Task<List<PurgeItem>> TablesAsync(IDbConnection connection, string plugin)
    {
        var tables = new List<PurgeItem>();

        foreach (var name in await TableNamesAsync(connection, plugin)) {
            var others = await UsesOfTableAsync(connection, name);
            tables.Add(new(PurgeKind.Table, name, await connection.ExecuteScalarAsync<long>($"SELECT COUNT(*) FROM `{name}`", commandTimeout: SecondsForATable)) { Keep = InUse(others)?.Why ?? PluginReason.None, Uses = others });
        }

        return tables;
    }

    /// <summary>The database refuses to drop a table that a foreign key of another table points at. The emulator makes no such key.</summary>
    private static async Task<List<PurgeUse>> UsesOfTableAsync(IDbConnection connection, string table) => await UsesAsync(connection, null,
        [("tables", "SELECT COUNT(DISTINCT TABLE_SCHEMA, TABLE_NAME) FROM information_schema.KEY_COLUMN_USAGE WHERE REFERENCED_TABLE_SCHEMA = DATABASE() AND REFERENCED_TABLE_NAME = @table AND TABLE_NAME <> @table")],
        new { table });

    /// <summary>Null when the count takes longer than a question to the database may take. It has a connection of its own, because a count that was ended can leave one that is of no use.</summary>
    private async Task<long?> PlayersAsync(List<PurgeItem> tables)
    {
        Checkpoint?.Invoke("before players");
        using var connection = _database.Connection();
        var withPlayers = (await connection.QueryAsync<string>("SELECT TABLE_NAME FROM information_schema.KEY_COLUMN_USAGE WHERE TABLE_SCHEMA = DATABASE() AND CONSTRAINT_NAME = 'PRIMARY' AND COLUMN_NAME = @column",
            new { column = PluginTable.PlayerIdColumn })).ToHashSet(StringComparer.Ordinal);
        var parts = tables.Where(table => table.Goes && withPlayers.Contains(table.Name)).Select(table => $"SELECT `{PluginTable.PlayerIdColumn}` FROM `{table.Name}`").ToList();

        try {
            return parts.Count == 0 ? 0 : await connection.ExecuteScalarAsync<long>($"SELECT COUNT(DISTINCT `{PluginTable.PlayerIdColumn}`) FROM ({string.Join(" UNION ALL ", parts)}) players");
        }
        catch (MySqlException e) when (e.ErrorCode == MySqlErrorCode.CommandTimeoutExpired) {
            return null;
        }
    }

    /// <param name="table"><c>server_settings</c> or <c>server_locale</c>.</param>
    private static async Task<IEnumerable<PurgeItem>> ValuesAsync(IDbConnection connection, string table, PurgeKind kind, string plugin) =>
        (await NamesAsync(connection, null, table, "key", $"plugin.{plugin}.")).Select(key => new PurgeItem(kind, key));

    /// <summary>The names in a column that start with exactly this text. The database compares without regard to case and accents, so the last word is here.</summary>
    private static async Task<List<string>> NamesAsync(IDbConnection connection, IDbTransaction? transaction, string table, string column, string prefix) =>
        (await connection.QueryAsync<string>($"SELECT DISTINCT `{column}` FROM `{table}` WHERE LEFT(`{column}`, @length) = @prefix", new { length = prefix.Length, prefix }, transaction, SecondsForATable))
        .Where(name => name.StartsWith(prefix, StringComparison.Ordinal)).Order(StringComparer.Ordinal).ToList();

    private static async Task<List<PurgeItem>> CountedAsync(IDbConnection connection, PurgeKind kind, string table, string plugin) =>
        await connection.ExecuteScalarAsync<long>($"SELECT COUNT(*) FROM `{table}` WHERE plugin_id = @plugin", new { plugin }, commandTimeout: SecondsForATable) is > 0 and var rows ? [new(kind, plugin, rows)] : [];

    private static async Task<IEnumerable<PurgeItem>> ResourcesAsync(IDbConnection connection, string plugin) =>
        (await connection.QueryAsync<(long Id, string Name)>("SELECT target_id, name FROM plugin_records WHERE kind = 'resource' AND plugin_id = @plugin ORDER BY target_id", new { plugin }))
        .Select(resource => new PurgeItem(PurgeKind.Resource, resource.Name) { Target = resource.Id, Keep = new(ReasonCode.NoRule, "Kept, this emulator cannot remove it.") });

    private static async Task<List<PurgeItem>> RegistrationsAsync(IDbConnection connection, string plugin)
    {
        var registrations = new List<PurgeItem>();

        foreach (var (name, kind) in (await connection.QueryAsync<(string, string)>("SELECT name, kind FROM plugin_registrations WHERE plugin_id = @plugin ORDER BY name", new { plugin })).ToList()) {
            var uses = await UsesAsync(connection, null, [(PlayerFurni, "SELECT COUNT(*) FROM items JOIN furniture ON furniture.id = items.base_item WHERE furniture.interaction_type = @name")], new { name });
            registrations.Add(new(kind switch { "interaction" => PurgeKind.Interaction, "ball" => PurgeKind.Ball, _ => PurgeKind.WiredBox }, name) { Uses = uses });
        }

        return registrations.OrderBy(item => item.Kind).ToList();
    }

    private static async Task<long> FurniThatStayAsync(IDbConnection connection, List<PurgeItem> furniture, List<PurgeItem> registrations) =>
        await connection.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM items JOIN furniture ON furniture.id = items.base_item WHERE furniture.id IN @rows OR furniture.interaction_type IN @names",
            new { rows = furniture.Select(row => row.Target).ToArray(), names = registrations.Select(registration => registration.Name).ToArray() }, commandTimeout: SecondsForATable);

    /// <summary>Writes down which plugin registered the keys. A purge keeps a key that nobody wrote down.</summary>
    public void NoteKeys(string plugin, IReadOnlyList<string> keys)
    {
        using var connection = _database.Connection();
        connection.Open();
        using var transaction = connection.BeginTransaction();
        connection.Execute("INSERT INTO plugin_permission_keys (`key`, plugin_id, first_seen, last_seen) VALUES (@key, @plugin, UTC_TIMESTAMP(), UTC_TIMESTAMP()) ON DUPLICATE KEY UPDATE plugin_id = @plugin, last_seen = UTC_TIMESTAMP()",
            keys.Select(key => new { key, plugin }), transaction);

        // The key has its plugin again. Without the mark it stops when the plugin is removed.
        connection.Execute("UPDATE acl_permissions SET is_kept = 0 WHERE is_kept = 1 AND `key` IN @keys", new { keys }, transaction);
        transaction.Commit();
    }

    /// <summary>The permission keys that something names: a record of the plugin, the hotel's list, a rank, a limit of a rank or a single player.</summary>
    private static async Task<List<PurgeItem>> KeysAsync(IDbConnection connection, PluginInstallation plugin, long[] goingPages)
    {
        var prefix = plugin.Id + ".";
        var recorded = (await connection.QueryAsync<string>("SELECT `key` FROM plugin_permission_keys WHERE plugin_id = @Id", plugin)).Where(name => name.StartsWith(prefix, StringComparison.Ordinal)).ToHashSet(StringComparer.Ordinal);
        var names = new SortedSet<string>(recorded, StringComparer.Ordinal);

        foreach (var (table, column) in new[] { ("acl_permissions", "key"), ("role_permissions", "permission_key"), ("role_limits", "limit_key"), ("user_permissions", "permission_key") }) {
            names.UnionWith(await NamesAsync(connection, null, table, column, prefix));
        }

        var keys = new List<PurgeItem>();

        foreach (var name in names) {
            var needs = await NeedsOfKeyAsync(connection, null, name, goingPages);
            var why = name.EndsWith(".*", StringComparison.Ordinal) ? new(ReasonCode.WildcardRight, "Kept, a right with a wildcard is not touched.")
                : PluginManifest.IsReserved(plugin.Id) ? KeyOfTheHotel
                : !recorded.Contains(name) ? NoRecord
                : InUse(needs)?.Why ?? PluginReason.None;
            keys.Add(new(PurgeKind.PermissionKey, name) { Keep = why, Uses = [.. needs, .. await HoldersOfKeyAsync(connection, name)] });
        }

        return keys;
    }

    private const string OfRanks = "ranks";
    private const string OfPlayers = "players";
    private const string OfLimits = "limits";
    private const string PlayerFurni = "player_furni";

    private static readonly PluginReason KeyOfTheHotel = new(ReasonCode.HotelKeys, "Kept, the hotel uses the id of the plugin as a word of its own, so the key can belong to the hotel.");
    private static readonly PluginReason NoRecord = new(ReasonCode.NoRecord, "Kept, no record says who made it.");

    /// <summary>The parts of the hotel that ask for a key. Without the key they would open for everybody or close for everybody.</summary>
    private static Task<List<PurgeUse>> NeedsOfKeyAsync(IDbConnection connection, IDbTransaction? transaction, string key, long[] goingPages) => UsesAsync(connection, transaction,
        PermissionLocks.All.Select(place => (WhatPoints(place.Table), CountOf(place, "@key") + (place.Table == "catalog_pages" ? " AND id NOT IN @goingPages" : ""))), new { key, goingPages });

    private static Task<List<PurgeUse>> HoldersOfKeyAsync(IDbConnection connection, string key) => UsesAsync(connection, null,
    [
        (OfRanks, "SELECT COUNT(*) FROM role_permissions WHERE permission_key = @key"),
        (OfPlayers, "SELECT COUNT(*) FROM user_permissions WHERE permission_key = @key"),
        (OfLimits, "SELECT COUNT(*) FROM role_limits WHERE limit_key = @key"),
    ], new { key });

    /// <summary>
    /// The furniture rows on record for the plugin, and the rows that look like rows of the plugin and have no record.
    /// Only a row that this installation made, that has its name still and that nothing points at goes.
    /// </summary>
    private static async Task<List<PurgeItem>> FurnitureAsync(IDbConnection connection, PluginInstallation plugin, long[] goingOffers)
    {
        var prefix = plugin.Id + "_";
        var recorded = await connection.QueryAsync<FurnitureRow>("SELECT furniture.id AS Id, furniture.item_name AS Name, furniture.sprite_id AS Sprite, furniture.type AS Type, record.name AS Recorded, record.install AS Install, record.is_released AS IsReleased "
            + "FROM plugin_records record JOIN furniture ON furniture.id = record.target_id WHERE record.kind = 'furniture' AND record.plugin_id = @Id ORDER BY furniture.id", plugin);
        var unknown = await connection.QueryAsync<FurnitureRow>("SELECT id AS Id, item_name AS Name, sprite_id AS Sprite, type AS Type FROM furniture WHERE LEFT(item_name, @length) = @prefix AND sprite_id >= @first "
            + "AND id NOT IN (SELECT target_id FROM plugin_records WHERE kind = 'furniture') ORDER BY id", new { length = prefix.Length, prefix, first = PluginFurnitureRows.FirstSpriteId });
        var foreignKeys = await ForeignKeysAsync(connection, "furniture");
        var items = new List<PurgeItem>();

        foreach (var row in recorded) {
            var uses = await UsesOfFurnitureAsync(connection, null, row, foreignKeys, goingOffers);
            items.Add(new(PurgeKind.Furniture, row.Recorded!) { Target = row.Id, Keep = WhyKept(plugin, row) ?? InUse(uses)?.Why ?? PluginReason.None, Uses = uses });
        }

        foreach (var row in unknown.Where(row => row.Name.StartsWith(prefix, StringComparison.Ordinal))) {
            items.Add(new(PurgeKind.Furniture, row.Name)
            {
                Target = row.Id,
                Keep = NoRecord,
                Uses = await UsesOfFurnitureAsync(connection, null, row, foreignKeys, goingOffers),
            });
        }

        return items;
    }

    private static PluginReason? WhyKept(PluginInstallation plugin, FurnitureRow row) =>
        MadeBy(plugin, row.Install, row.IsReleased) is { Code: not ReasonCode.None } other ? other
        : row.Name != row.Recorded || !row.Name.StartsWith(plugin.Id + "_", StringComparison.Ordinal) ? OtherName
        : null;

    /// <summary>Every column in the hotel with a foreign key to the rows of a table, also one of a table that this code does not know.</summary>
    private static async Task<List<(string Table, string Column)>> ForeignKeysAsync(IDbConnection connection, string table) =>
        (await connection.QueryAsync<(string, string)>("SELECT TABLE_NAME, COLUMN_NAME FROM information_schema.KEY_COLUMN_USAGE WHERE TABLE_SCHEMA = DATABASE() "
            + "AND REFERENCED_TABLE_SCHEMA = DATABASE() AND REFERENCED_TABLE_NAME = @table AND REFERENCED_COLUMN_NAME = 'id' ORDER BY TABLE_NAME, COLUMN_NAME", new { table })).ToList();

    private static string WhatPoints(string table) => table switch
    {
        "items" => PlayerFurni,
        "user_presents" => "gifts",
        "catalog_offer_products" => "catalog_offers",
        "catalog_marketplace_offers" => "marketplace_offers",
        "crafting_altars_recipes" => "crafting_altars",
        "crafting_recipes_ingredients" => "crafting_ingredients",
        "room_music_disc_definitions" => "music_discs",
        "room_chat_styles" => "chat_styles",
        "badge_definitions" => "badges",
        "club_gift_offers" => "club_gifts",
        "catalog_offer_limited" => "limited_offers",
        _ => table,
    };

    private static Task<List<PurgeUse>> UsesOfFurnitureAsync(IDbConnection connection, IDbTransaction? transaction, FurnitureRow row, List<(string Table, string Column)> foreignKeys, long[] goingOffers)
    {
        var known = foreignKeys.Select(key => (WhatPoints(key.Table), CountOf(key, "@Id") + (key.Table == "catalog_offer_products" ? " AND offer_id NOT IN @goingOffers" : "")));

        return UsesAsync(connection, transaction, known.Concat(LoosePointers), new
        {
            row.Id,
            row.Name,
            row.Type,
            row.Sprite,
            IdText = row.Id.ToString(CultureInfo.InvariantCulture),
            SpriteText = row.Sprite.ToString(CultureInfo.InvariantCulture),
            Product = row.Type == "s" ? ProductItemType.FloorItem : ProductItemType.WallItem,
            Contract = $"\"Wall\":{(row.Type == "s" ? "false" : "true")},\"SpriteId\":{row.Sprite}([^0-9]|$)",
            Reward = $"furni#{row.Id}([^0-9]|$)",
            goingOffers,
        });
    }

    /// <summary>The kind of a collectible that is a floor furni with clothes in it.</summary>
    private const int ClothingFurni = 11;

    /// <summary>What names a furniture row without a foreign key: by its id, its item name, or its kind and sprite id.</summary>
    private static readonly (string What, string Sql)[] LoosePointers =
    [
        ("campaign_rewards", "SELECT COUNT(*) FROM campaign_calendar_rewards WHERE item_id = @Id"),
        ("hotel_settings", "SELECT COUNT(*) FROM server_settings WHERE `key` = 'camera.item_id' AND TRIM(`value`) = @IdText OR `key` = 'landing.bonus_rare.item_name' AND TRIM(`value`) = @Name"),
        ("talent_gifts", "SELECT COUNT(*) FROM talents WHERE LOCATE(CONCAT('|', @Name, '|'), CONCAT('|', data_gifts, '|')) > 0"),
        ("reward_track_prizes", "SELECT COUNT(*) FROM reward_track_prizes WHERE product_item_type_id = @Product AND TRIM(reward_type) = @SpriteText"),
        ("daily_task_rewards", "SELECT COUNT(*) FROM daily_task_rewards WHERE product_item_type_id = @Product AND TRIM(reward_type_id) = @SpriteText"),
        ("mintable_items", "SELECT COUNT(*) FROM collectible_mintable_items WHERE item_type = @Type AND sprite_id = @Sprite"),
        ("pet_packages", "SELECT COUNT(*) FROM furniture WHERE id <> @Id AND LOCATE(CONCAT(' ', @Name, ' '), CONCAT(custom_params, ' ')) > 0"),
        ("quests", $"SELECT COUNT(*) FROM quests WHERE goal_type = {(int)QuestType.ExploreFindItem} AND goal_data = @Id"),
        ("collectibles", $"SELECT COUNT(*) FROM collectible_products WHERE (product_type = @Product OR product_type = {ClothingFurni} AND @Type = 's') AND TRIM(item_type_id) = @SpriteText"),
        ("catalog_promotions", "SELECT COUNT(*) FROM catalog_promotions WHERE item_type = 2 AND product_code = @Name"),
        ("wired_contracts", "SELECT COUNT(*) FROM wired_contracts WHERE contract REGEXP @Contract"),
        ("wired_rewards", "SELECT COUNT(*) FROM wired_item_configurations WHERE configuration REGEXP @Reward OR LOCATE(@Name, configuration) > 0"),
    ];

    private sealed class CatalogRow
    {
        public long Id { get; set; }
        public string Name { get; set; } = "";
        public string Recorded { get; set; } = "";
        public long Install { get; set; }
        public bool IsReleased { get; set; }
    }

    private sealed class FurnitureRow
    {
        public long Id { get; set; }
        public string Name { get; set; } = "";
        public string? Recorded { get; set; }
        public long Install { get; set; }
        public bool IsReleased { get; set; }
        public int Sprite { get; set; }
        public string Type { get; set; } = "";
    }
}
