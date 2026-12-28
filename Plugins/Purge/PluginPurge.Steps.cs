using System.Data;
using System.Text.Json;
using Dapper;

namespace Plus.Plugins.Purge;

/// <summary>The deletes. Each one checks its thing again, and is stored in one transaction with the note that it is done.</summary>
internal sealed partial class PluginPurge
{
    private const int OnceKeysPerDelete = 5000;
    private const int SecondsForATable = 600;

    private static readonly PluginReason NotOfThePlugin = new(ReasonCode.NoRule, "Kept, the name is not one of this plugin.");

    /// <summary>Makes a plan a purge that runs. The code is spent.</summary>
    public bool Start(PurgePlan plan) => Change("UPDATE plugin_purges SET state = 'running', code_hash = NULL, reason_code = '', reason = '', changed_at = UTC_TIMESTAMP() " + OnePlan + " AND state = 'planned'", plan) > 0;

    /// <summary>Notes that the deletes begin. False when the plan was cancelled before that.</summary>
    public bool Begin(PurgePlan plan) => Change("UPDATE plugin_purges SET begun = 1, changed_at = UTC_TIMESTAMP() " + OnePlan + " AND state = 'running'", plan) > 0;

    /// <summary>Ends a purge that has not begun to delete.</summary>
    public void Fail(PurgePlan plan, PluginReason reason) =>
        Change("UPDATE plugin_purges SET state = 'failed', reason_code = @code, reason = @Text, changed_at = UTC_TIMESTAMP() " + OnePlan + " AND state = 'running' AND begun = 0", plan, reason);

    /// <summary>Says why a purge that runs does not go on now, or takes it back.</summary>
    public void NoteProblem(PurgePlan plan, PluginReason problem) =>
        Change("UPDATE plugin_purges SET reason_code = @code, reason = @Text, changed_at = UTC_TIMESTAMP() " + OnePlan + " AND state = 'running'", plan, problem);

    public void Finish(PurgePlan plan) => Change("UPDATE plugin_purges SET state = 'done', reason_code = '', reason = '', changed_at = UTC_TIMESTAMP() " + OnePlan + " AND state = 'running' AND begun = 1", plan);

    private int Change(string sql, PurgePlan plan, PluginReason? reason = null)
    {
        using var connection = _database.Connection();

        return connection.Execute(sql, new { plan.Plugin.Id, removal = plan.Removal, code = PluginReason.Word(reason?.Code ?? ReasonCode.None), Text = reason?.Text ?? "" });
    }

    /// <summary>Runs one delete together with its note. A purge that does not run any more deletes nothing.</summary>
    /// <param name="work">Returns the thing with how much of it was removed, or with the reason why it stays.</param>
    private PurgeItem InStep(PurgePlan plan, PurgeItem item, Func<IDbConnection, IDbTransaction, PurgeItem> work)
    {
        using var connection = _database.Connection();
        connection.Open();
        using var transaction = connection.BeginTransaction();

        if (connection.ExecuteScalar<int>($"SELECT COUNT(*) FROM plugin_purges {OnePlan} AND state = 'running' AND begun = 1 LOCK IN SHARE MODE", new { plan.Plugin.Id, removal = plan.Removal }, transaction) == 0) {
            throw new InvalidOperationException($"The purge {plan.Removal} of the plugin {plan.Plugin.Id} does not run.");
        }

        var result = work(connection, transaction);
        connection.Execute($"UPDATE plugin_purge_items SET removed = @Removed, reason_code = @code, reason = @Text, uses = @uses, done_at = UTC_TIMESTAMP() {OnePlan} AND position = @Position",
            new { plan.Plugin.Id, removal = plan.Removal, item.Position, result.Removed, code = PluginReason.Word(result.Keep.Code), result.Keep.Text, uses = JsonSerializer.Serialize(result.Uses) }, transaction);
        transaction.Commit();
        Checkpoint?.Invoke($"after {PurgeItem.Word(item.Kind)} {item.Name}");

        return result;
    }

    private static PurgeItem Gone(PurgeItem item) => item with { Removed = item.Count };

    /// <summary>Notes that something outside the database is done.</summary>
    public void Note(PurgePlan plan, PurgeItem item) => InStep(plan, item, (_, _) => item);

    /// <summary>Removes the offers of a plugin and then its pages, from the inner ones to the outer ones.</summary>
    /// <returns>True when something was removed.</returns>
    public bool RemoveCatalog(PurgePlan plan, IReadOnlyList<PurgeItem> items)
    {
        var removed = false;

        foreach (var offer in items.Where(item => item.Kind == PurgeKind.CatalogOffer)) {
            removed |= InStep(plan, offer, (connection, transaction) => RemoveRecorded(connection, transaction, plan, offer, "catalog_offer", "catalog_offers")).Goes;
        }

        var pages = items.Where(item => item.Kind == PurgeKind.CatalogPage).ToList();

        while (pages.Count > 0) {
            var free = pages.Where(page => !HoldsSomething(page.Target)).ToList();

            // What is left holds something that stays.
            foreach (var page in free.Count > 0 ? free : pages.ToList()) {
                removed |= InStep(plan, page, (connection, transaction) =>
                {
                    connection.Execute("SELECT id FROM catalog_pages WHERE id = @Target FOR UPDATE", page, transaction);

                    return InUse(UsesOfPageAsync(connection, transaction, page.Target, [], []).GetAwaiter().GetResult()) is { } uses
                        ? page with { Keep = uses.Why, Uses = uses.Uses }
                        : RemoveRecorded(connection, transaction, plan, page, "catalog_page", "catalog_pages");
                }).Goes;
                pages.Remove(page);
            }
        }

        return removed;

        bool HoldsSomething(long page)
        {
            using var connection = _database.Connection();

            return UsesOfPageAsync(connection, null, page, [], []).GetAwaiter().GetResult().Count > 0;
        }
    }

    /// <summary>Removes a row with its record. Without a record of this installation the row stays.</summary>
    private static PurgeItem RemoveRecorded(IDbConnection connection, IDbTransaction transaction, PurgePlan plan, PurgeItem item, string kind, string table)
    {
        var values = new { kind, item.Target, plan.Plugin.Id, plan.Plugin.Install };

        if (connection.Execute("DELETE FROM plugin_records WHERE kind = @kind AND target_id = @Target AND plugin_id = @Id AND install = @Install", values, transaction) == 0) {
            return item with { Keep = NoRecord };
        }

        connection.Execute($"DELETE FROM `{table}` WHERE id = @Target", values, transaction);

        return Gone(item);
    }

    /// <summary>Removes the furniture rows that nothing points at. Returns the ids of the rows that are gone.</summary>
    public IReadOnlyList<uint> RemoveFurniture(PurgePlan plan, IReadOnlyList<PurgeItem> items)
    {
        List<(string Table, string Column)> foreignKeys;

        using (var connection = _database.Connection()) {
            foreignKeys = ForeignKeysAsync(connection).GetAwaiter().GetResult();
        }

        return items.Where(item => InStep(plan, item, (connection, transaction) => RemoveRow(connection, transaction, plan, item, foreignKeys)).Goes).Select(item => (uint)item.Target).ToList();
    }

    private static PurgeItem RemoveRow(IDbConnection connection, IDbTransaction transaction, PurgePlan plan, PurgeItem item, List<(string Table, string Column)> foreignKeys)
    {
        // A foreign key needs this row to stand still, so nothing new can point at it until the end of the transaction. What was on its way is waited for.
        var row = connection.QuerySingleOrDefault<FurnitureRow>("SELECT id AS Id, item_name AS Name, sprite_id AS Sprite, type AS Type FROM furniture WHERE id = @Target FOR UPDATE", item, transaction);
        var record = connection.QuerySingleOrDefault<(string? Name, long Install)>("SELECT name, install FROM plugin_records WHERE kind = 'furniture' AND target_id = @Target AND plugin_id = @Id FOR UPDATE",
            new { item.Target, plan.Plugin.Id }, transaction);

        if (record.Name == null) {
            return row == null ? Gone(item) : item with { Keep = NoRecord };
        }

        if (row != null) {
            (row.Recorded, row.Install) = record;

            if (WhyKept(plan.Plugin, row) is { } why) {
                return item with { Keep = why };
            }

            if (InUse(UsesOfFurnitureAsync(connection, transaction, row, foreignKeys, []).GetAwaiter().GetResult()) is { } uses) {
                return item with { Keep = uses.Why, Uses = uses.Uses };
            }
        }

        connection.Execute("DELETE FROM furniture WHERE id = @Target; DELETE FROM plugin_records WHERE kind = 'furniture' AND target_id = @Target", item, transaction);

        return Gone(item);
    }

    /// <summary>Removes settings and texts by their exact keys. Returns the keys that are gone.</summary>
    public IReadOnlyList<string> RemoveValues(PurgePlan plan, IReadOnlyList<PurgeItem> items)
    {
        var prefix = $"plugin.{plan.Plugin.Id}.";

        return items.Where(item => InStep(plan, item, (connection, transaction) =>
        {
            if (!item.Name.StartsWith(prefix, StringComparison.Ordinal)) {
                return item with { Keep = NotOfThePlugin };
            }

            connection.Execute($"DELETE FROM `{(item.Kind == PurgeKind.Setting ? "server_settings" : "server_locale")}` WHERE `key` = @Name AND BINARY `key` = @Name", item, transaction);

            return Gone(item);
        }).Goes).Select(item => item.Name).ToList();
    }

    /// <summary>
    /// Removes the permission keys that no part of the hotel asks for, with what ranks and players hold of them.
    /// A key that is still needed is marked, so the hotel goes on knowing it without the plugin.
    /// </summary>
    public void RemoveKeys(PurgePlan plan, IReadOnlyList<PurgeItem> items)
    {
        using (var connection = _database.Connection()) {
            foreach (var item in items.Where(item => item.Keep.Code == ReasonCode.InUse)) {
                KeepKey(connection, null, plan, item.Name);
            }
        }

        foreach (var item in items.Where(item => !item.Done)) {
            InStep(plan, item, (connection, transaction) =>
            {
                if (!item.Name.StartsWith(plan.Plugin.Id + ".", StringComparison.Ordinal) || item.Name.EndsWith('*')) {
                    return item with { Keep = NotOfThePlugin };
                }

                if (PluginManifest.IsReserved(plan.Plugin.Id)) {
                    return item with { Keep = KeyOfTheHotel };
                }

                if (connection.QuerySingleOrDefault<string>("SELECT plugin_id FROM plugin_permission_keys WHERE `key` = @Name FOR UPDATE", item, transaction) != plan.Plugin.Id) {
                    return item with { Keep = NoRecord };
                }

                connection.Execute("SELECT `key` FROM acl_permissions WHERE `key` = @Name FOR UPDATE", item, transaction);

                if (InUse(NeedsOfKeyAsync(connection, transaction, item.Name, []).GetAwaiter().GetResult()) is { } needs) {
                    KeepKey(connection, transaction, plan, item.Name);

                    return item with { Keep = needs.Why, Uses = needs.Uses };
                }

                connection.Execute("DELETE FROM role_permissions WHERE permission_key = @Name; DELETE FROM role_limits WHERE limit_key = @Name; "
                    + "DELETE FROM user_permissions WHERE permission_key = @Name; DELETE FROM acl_permissions WHERE `key` = @Name; DELETE FROM plugin_permission_keys WHERE `key` = @Name", item, transaction);

                return Gone(item);
            });
        }
    }

    private static void KeepKey(IDbConnection connection, IDbTransaction? transaction, PurgePlan plan, string key) =>
        connection.Execute("INSERT INTO acl_permissions (`key`, category, is_kept) VALUES (@key, @Id, 1) ON DUPLICATE KEY UPDATE is_kept = 1", new { key, plan.Plugin.Id }, transaction);

    public void RemoveOnceKeys(PurgePlan plan, PurgeItem item)
    {
        using (var connection = _database.Connection()) {
            // In parts, so the table is never closed for long. The last part goes with the note.
            while (connection.Execute($"DELETE FROM plugin_once_keys WHERE plugin_id = @Id LIMIT {OnceKeysPerDelete}", plan.Plugin) == OnceKeysPerDelete) {
            }
        }

        InStep(plan, item, (_, _) => Gone(item));
    }

    /// <summary>Drops a table by its exact name. A drop cannot be part of a transaction, so a table that is gone already counts as removed.</summary>
    public void RemoveTable(PurgePlan plan, PurgeItem item)
    {
        var prefix = $"plg_{plan.Plugin.Id}_";

        if (!item.Name.StartsWith(prefix, StringComparison.Ordinal) || !TableNameRule().IsMatch(item.Name[prefix.Length..])) {
            Note(plan, item with { Keep = NotOfThePlugin });

            return;
        }

        using var connection = _database.Connection();
        connection.Open();
        var rows = item.Count;

        if (TableNamesAsync(connection, plan.Plugin.Id).GetAwaiter().GetResult().Contains(item.Name)) {
            if (InUse(UsesOfTableAsync(connection, item.Name).GetAwaiter().GetResult()) is { } uses) {
                Note(plan, item with { Keep = uses.Why, Uses = uses.Uses });

                return;
            }

            rows = connection.ExecuteScalar<long>($"SELECT COUNT(*) FROM `{item.Name}`", commandTimeout: SecondsForATable);

            if (rows > item.Count) {
                Note(plan, item with { Keep = new(ReasonCode.RowsAdded, $"Kept, the table has {rows} rows and the plan names {item.Count}.") });

                return;
            }

            connection.Execute($"DROP TABLE IF EXISTS `{item.Name}`", commandTimeout: SecondsForATable);
        }

        Checkpoint?.Invoke($"worked table {item.Name}");
        Note(plan, item with { Removed = rows });
    }

    /// <summary>Removes one row of <c>plugin_registrations</c>.</summary>
    public void RemoveRegistration(PurgePlan plan, PurgeItem item) => InStep(plan, item, (connection, transaction) =>
    {
        connection.Execute("DELETE FROM plugin_registrations WHERE plugin_id = @Id AND name = @Name", new { plan.Plugin.Id, item.Name }, transaction);

        return Gone(item);
    });

    public void RemoveSavedEvent(PurgePlan plan, PurgeItem item) => InStep(plan, item, (connection, transaction) =>
    {
        connection.Execute("DELETE FROM plugin_storage_state WHERE plugin_id = @Id", plan.Plugin, transaction);

        return Gone(item);
    });
}
