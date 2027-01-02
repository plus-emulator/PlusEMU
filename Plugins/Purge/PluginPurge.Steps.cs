using System.Data;
using System.Text.Json;
using Dapper;

namespace Plus.Plugins.Purge;

/// <summary>The deletes. Each one checks its thing again, and is stored in one transaction with the note that it is done.</summary>
internal sealed partial class PluginPurge
{
    private const int OnceKeysPerDelete = 5000;
    private const int SecondsForATable = 600;
    private const int MostFailuresOfATry = 100;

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

    /// <summary>Ends a purge that deleted something and could not remove everything. A new plan can take the rest.</summary>
    public void FinishWithRest(PurgePlan plan, PluginReason reason) =>
        Change("UPDATE plugin_purges SET state = 'failed', reason_code = @code, reason = @Text, changed_at = UTC_TIMESTAMP() " + OnePlan + " AND state = 'running' AND begun = 1", plan, reason);

    /// <param name="reason">What is left to say about a purge that is over, or <see cref="PluginReason.None"/>.</param>
    public void Finish(PurgePlan plan, PluginReason reason)
    {
        using var connection = _database.Connection();
        connection.Open();
        using var transaction = connection.BeginTransaction();
        var values = new { plan.Plugin.Id, plan.Plugin.Install, removal = plan.Removal, code = PluginReason.Word(reason.Code), reason.Text };

        // The installation is over. What it leaves can go with a later purge of the same id, when nothing points at it any more.
        if (connection.Execute($"UPDATE plugin_purges SET state = 'done', reason_code = @code, reason = @Text, changed_at = UTC_TIMESTAMP() {OnePlan} AND state = 'running' AND begun = 1", values, transaction) > 0) {
            connection.Execute("UPDATE plugin_records SET is_released = 1 WHERE plugin_id = @Id AND install = @Install", values, transaction);
            connection.Execute($"UPDATE plugin_purges SET reason_code = @code, reason = @Text, changed_at = UTC_TIMESTAMP() WHERE plugin_id = @Id AND install = @Install AND {IsUnfinished}",
                new { plan.Plugin.Id, plan.Plugin.Install, code = PluginReason.Word(Completed.Code), Completed.Text }, transaction);
        }

        transaction.Commit();
    }

    /// <summary>
    /// The name that the folders of a purge get before they are deleted. Only the emulator chooses it, so no folder that comes later has it.
    /// It is the same for the whole purge, also after the emulator started again.
    /// </summary>
    public string Aside(PurgePlan plan)
    {
        using var connection = _database.Connection();
        var values = new { plan.Plugin.Id, removal = plan.Removal, name = ".purge-" + Guid.NewGuid().ToString("N") };
        connection.Execute($"UPDATE plugin_purges SET aside = @name {OnePlan} AND aside = ''", values);

        return connection.QuerySingle<string>($"SELECT aside FROM plugin_purges {OnePlan}", values);
    }

    public void NoteAside(PurgePlan plan, PurgeItem item)
    {
        using var connection = _database.Connection();
        connection.Execute($"UPDATE plugin_purge_items SET is_aside = 1 {OnePlan} AND position = @Position", new { plan.Plugin.Id, removal = plan.Removal, item.Position });
    }

    /// <summary>Notes that the purge is done with these things and that they stay.</summary>
    public void NoteKept(PurgePlan plan, IEnumerable<PurgeItem> items)
    {
        using var connection = _database.Connection();
        connection.Open();
        using var transaction = connection.BeginTransaction();
        connection.Execute($"UPDATE plugin_purge_items SET reason_code = @code, reason = @Text, done_at = UTC_TIMESTAMP() {OnePlan} AND position = @Position AND done_at IS NULL",
            items.Select(item => new { plan.Plugin.Id, removal = plan.Removal, item.Position, code = PluginReason.Word(item.Keep.Code), item.Keep.Text }), transaction);
        transaction.Commit();
    }

    /// <summary>Takes each thing on its own, so one that cannot be removed does not hold back the others. What failed is thrown at the end.</summary>
    /// <exception cref="AggregateException">At least one thing could not be removed.</exception>
    public void Each(IEnumerable<PurgeItem> items, Action<PurgeItem> remove)
    {
        var failed = new List<Exception>();

        foreach (var item in items) {
            try {
                remove(item);
            }
            catch (Exception e) {
                failed.Add(e);

                // Without the database every other thing would only wait for it too.
                if (failed.Count == MostFailuresOfATry || !Answers()) {
                    break;
                }
            }
        }

        if (failed.Count > 0) {
            throw new AggregateException(failed);
        }
    }

    private bool Answers()
    {
        try {
            using var connection = _database.Connection();

            return connection.ExecuteScalar<int>("SELECT 1") == 1;
        }
        catch (Exception) {
            return false;
        }
    }

    private int Change(string sql, PurgePlan plan, PluginReason? reason = null)
    {
        using var connection = _database.Connection();

        return connection.Execute(sql, new { plan.Plugin.Id, removal = plan.Removal, code = PluginReason.Word(reason?.Code ?? ReasonCode.None), Text = reason?.Text ?? "" });
    }

    /// <summary>Runs one delete together with its note. A purge that does not run any more deletes nothing.</summary>
    /// <param name="work">Returns the thing with how much of it was removed, or with the reason why it stays.</param>
    /// <param name="more">Asked after the work. True when the thing needs another step.</param>
    private void InStep(PurgePlan plan, PurgeItem item, Func<IDbConnection, IDbTransaction, PurgeItem> work, Func<bool>? more = null)
    {
        using var connection = _database.Connection();
        connection.Open();
        using var transaction = connection.BeginTransaction();

        if (connection.ExecuteScalar<int>($"SELECT COUNT(*) FROM plugin_purges {OnePlan} AND state = 'running' AND begun = 1 LOCK IN SHARE MODE", new { plan.Plugin.Id, removal = plan.Removal }, transaction) == 0) {
            throw new InvalidOperationException($"The purge {plan.Removal} of the plugin {plan.Plugin.Id} does not run.");
        }

        var result = work(connection, transaction);
        var done = more?.Invoke() != true;
        connection.Execute($"UPDATE plugin_purge_items SET removed = @Removed, reason_code = @code, reason = @Text, uses = @uses, done_at = IF(@done, UTC_TIMESTAMP(), NULL) {OnePlan} AND position = @Position",
            new { plan.Plugin.Id, removal = plan.Removal, item.Position, result.Removed, code = PluginReason.Word(result.Keep.Code), result.Keep.Text, uses = JsonSerializer.Serialize(result.Uses), done }, transaction);
        transaction.Commit();
        Checkpoint?.Invoke($"{(done ? "after" : "worked")} {PurgeItem.Word(item.Kind)} {item.Name}");
    }

    private static PurgeItem Gone(PurgeItem item) => item with { Removed = item.Count };

    /// <summary>Notes that something outside the database is done.</summary>
    public void Note(PurgePlan plan, PurgeItem item) => InStep(plan, item, (_, _) => item);

    /// <summary>Removes the offers of a plugin and then its pages, from the inner ones to the outer ones.</summary>
    public void RemoveCatalog(PurgePlan plan, IReadOnlyList<PurgeItem> items)
    {
        AggregateException? failed = null;
        List<(string Table, string Column)> foreignKeys;

        using (var connection = _database.Connection()) {
            foreignKeys = ForeignKeysAsync(connection, "catalog_offers").GetAwaiter().GetResult();
        }

        Try(items.Where(item => item.Kind == PurgeKind.CatalogOffer), offer => InStep(plan, offer, (connection, transaction) =>
            RemoveEntry(connection, transaction, plan, offer, () => UsesOfOfferAsync(connection, transaction, plan.Plugin, offer.Target, foreignKeys).GetAwaiter().GetResult())));
        var pages = items.Where(item => item.Kind == PurgeKind.CatalogPage).ToList();

        while (pages.Count > 0) {
            var free = pages.Where(page => !HoldsSomething(page.Target)).ToList();

            if (free.Count == 0) {
                if (failed != null) {
                    // What such a page holds can still go at the next try.
                    break;
                }

                // What is left holds something that stays.
                free = pages;
            }

            pages = pages.Except(free).ToList();
            Try(free, page => InStep(plan, page, (connection, transaction) =>
                RemoveEntry(connection, transaction, plan, page, () => UsesOfPageAsync(connection, transaction, page.Target, [], []).GetAwaiter().GetResult())));
        }

        if (failed != null) {
            throw failed;
        }

        void Try(IEnumerable<PurgeItem> some, Action<PurgeItem> remove)
        {
            try {
                Each(some, remove);
            }
            catch (AggregateException e) {
                failed ??= e;
            }
        }

        bool HoldsSomething(long page)
        {
            using var connection = _database.Connection();

            return UsesOfPageAsync(connection, null, page, [], []).GetAwaiter().GetResult().Count > 0;
        }
    }

    /// <summary>Removes an offer or a page with its record, when it still is what the plugin made and nothing points at it.</summary>
    private static PurgeItem RemoveEntry(IDbConnection connection, IDbTransaction transaction, PurgePlan plan, PurgeItem item, Func<List<PurgeUse>> uses)
    {
        var table = CatalogTable(item.Kind).Table;

        // A foreign key needs the entry to stand still, so nothing new can point at it until the end of the transaction.
        var there = connection.ExecuteScalar<long?>($"SELECT id FROM `{table}` WHERE id = @Target FOR UPDATE", item, transaction) != null;
        var row = CatalogRowsAsync(connection, transaction, plan.Plugin, item.Kind, item.Target).GetAwaiter().GetResult().SingleOrDefault();

        if (there && row == null) {
            return item with { Keep = NoRecord };
        }

        if (row != null && WhyKept(plan.Plugin, row) is { } why) {
            return item with { Keep = why };
        }

        if (row != null && InUse(uses()) is { } used) {
            return item with { Keep = used.Why, Uses = used.Uses };
        }

        connection.Execute($"DELETE FROM `{table}` WHERE id = @Target; DELETE FROM plugin_records WHERE kind = @kind AND target_id = @Target AND plugin_id = @Id",
            new { item.Target, kind = PurgeItem.Word(item.Kind), plan.Plugin.Id }, transaction);

        return Gone(item);
    }

    /// <summary>Removes the furniture rows that nothing points at.</summary>
    public void RemoveFurniture(PurgePlan plan, IReadOnlyList<PurgeItem> items)
    {
        List<(string Table, string Column)> foreignKeys;

        using (var connection = _database.Connection()) {
            foreignKeys = ForeignKeysAsync(connection, "furniture").GetAwaiter().GetResult();
        }

        Each(items, item => InStep(plan, item, (connection, transaction) => RemoveRow(connection, transaction, plan, item, foreignKeys)));
    }

    private static PurgeItem RemoveRow(IDbConnection connection, IDbTransaction transaction, PurgePlan plan, PurgeItem item, List<(string Table, string Column)> foreignKeys)
    {
        // A foreign key needs this row to stand still, so nothing new can point at it until the end of the transaction. What was on its way is waited for.
        var row = connection.QuerySingleOrDefault<FurnitureRow>("SELECT id AS Id, item_name AS Name, sprite_id AS Sprite, type AS Type FROM furniture WHERE id = @Target FOR UPDATE", item, transaction);
        var record = connection.QuerySingleOrDefault<(string? Name, long Install, bool IsReleased)>("SELECT name, install, is_released FROM plugin_records WHERE kind = 'furniture' AND target_id = @Target AND plugin_id = @Id FOR UPDATE",
            new { item.Target, plan.Plugin.Id }, transaction);

        if (record.Name == null) {
            return row == null ? Gone(item) : item with { Keep = NoRecord };
        }

        if (row != null) {
            (row.Recorded, row.Install, row.IsReleased) = record;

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

    /// <summary>Removes settings and texts by their exact keys.</summary>
    public void RemoveValues(PurgePlan plan, IReadOnlyList<PurgeItem> items)
    {
        var prefix = $"plugin.{plan.Plugin.Id}.";

        Each(items, item => InStep(plan, item, (connection, transaction) =>
        {
            if (!item.Name.StartsWith(prefix, StringComparison.Ordinal)) {
                return item with { Keep = NotOfThePlugin };
            }

            connection.Execute($"DELETE FROM `{(item.Kind == PurgeKind.Setting ? "server_settings" : "server_locale")}` WHERE `key` = @Name AND BINARY `key` = @Name", item, transaction);

            return Gone(item);
        }));
    }

    /// <summary>
    /// Removes the permission keys that no part of the hotel asks for, with what ranks and players hold of them.
    /// A key that is still needed is marked, so the hotel goes on knowing it without the plugin. This does not depend on the reason why it stays.
    /// </summary>
    public void RemoveKeys(PurgePlan plan, IReadOnlyList<PurgeItem> items)
    {
        using (var connection = _database.Connection()) {
            foreach (var item in items.Where(item => !item.Goes && NeedsOfKeyAsync(connection, null, item.Name, []).GetAwaiter().GetResult().Count > 0)) {
                KeepKey(connection, null, plan, item.Name);
            }
        }

        Each(items.Where(item => !item.Done), item => InStep(plan, item, (connection, transaction) =>
        {
            if (!item.Name.StartsWith(plan.Plugin.Id + ".", StringComparison.Ordinal) || item.Name.EndsWith('*')) {
                return item with { Keep = NotOfThePlugin };
            }

            connection.Execute("SELECT `key` FROM acl_permissions WHERE `key` = @Name FOR UPDATE", item, transaction);
            var needs = InUse(NeedsOfKeyAsync(connection, transaction, item.Name, []).GetAwaiter().GetResult());

            if (needs != null) {
                KeepKey(connection, transaction, plan, item.Name);
            }

            if (PluginManifest.IsReserved(plan.Plugin.Id)) {
                return item with { Keep = KeyOfTheHotel };
            }

            if (connection.QuerySingleOrDefault<string>("SELECT plugin_id FROM plugin_permission_keys WHERE `key` = @Name FOR UPDATE", item, transaction) != plan.Plugin.Id) {
                return item with { Keep = NoRecord };
            }

            if (needs is { } uses) {
                return item with { Keep = uses.Why, Uses = uses.Uses };
            }

            connection.Execute("DELETE FROM role_permissions WHERE permission_key = @Name; DELETE FROM role_limits WHERE limit_key = @Name; "
                + "DELETE FROM user_permissions WHERE permission_key = @Name; DELETE FROM acl_permissions WHERE `key` = @Name; DELETE FROM plugin_permission_keys WHERE `key` = @Name", item, transaction);

            return Gone(item);
        }));
    }

    private static void KeepKey(IDbConnection connection, IDbTransaction? transaction, PurgePlan plan, string key) =>
        connection.Execute("INSERT INTO acl_permissions (`key`, category, is_kept) VALUES (@key, @Id, 1) ON DUPLICATE KEY UPDATE is_kept = 1", new { key, plan.Plugin.Id }, transaction);

    public void RemoveOnceKeys(PurgePlan plan, PurgeItem item)
    {
        var (removed, rows) = (item.Removed, OnceKeysPerDelete);

        // In parts, so the table is never closed for long.
        while (rows == OnceKeysPerDelete) {
            InStep(plan, item, (connection, transaction) =>
            {
                rows = connection.Execute($"DELETE FROM plugin_once_keys WHERE plugin_id = @Id LIMIT {OnceKeysPerDelete}", plan.Plugin, transaction);
                removed += rows;

                return item with { Removed = removed };
            }, more: () => rows == OnceKeysPerDelete);
        }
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
