using System.Data;
using System.Text.Json;
using Dapper;

namespace Plus.Plugins.Purge;

internal enum PurgeState
{
    Planned,
    Running,
    Done,
    Cancelled,
    Failed,
}

/// <summary>The plan of one uninstall, as the database has it.</summary>
/// <param name="Begun">True from right before the first delete. The purge then runs to its end.</param>
internal sealed record PurgePlan(PluginInstallation Plugin, string Removal, PurgeState State, bool Begun, PluginReason Reason, PurgeTotals Totals, byte[]? CodeHash, DateTimeOffset CodeUntil)
{
    /// <summary>A plan that deleted something keeps its items, because they say what is left.</summary>
    public bool CanBeMadeAgain => !Begun && State is (PurgeState.Planned or PurgeState.Failed);
}

internal sealed partial class PluginPurge
{
    private const string OnePlan = "WHERE plugin_id = @Id AND removal = @removal";

    /// <summary>A purge that is over and could not remove everything.</summary>
    private const string IsUnfinished = "state = 'failed' AND begun = 1 AND reason_code = 'could_not_remove'";

    private static readonly PluginReason Cancelled = new(ReasonCode.PurgeCancelled, "This uninstall was cancelled. Its plan can never run.");
    private static readonly PluginReason Replaced = new(ReasonCode.PurgeReplaced, "A later uninstall of this plugin has a plan.");
    private static readonly PluginReason Completed = new(ReasonCode.PurgeReplaced, "Something could not be removed, and a later purge took the rest.");

    /// <summary>Writes a plan down. A plan with this number that did not run yet is replaced, and the plans of earlier uninstalls end.</summary>
    /// <returns>False when the plan with this number cannot be made any more, or another purge of the plugin runs.</returns>
    public bool SavePlan(PluginInstallation plugin, string removal, IReadOnlyList<PurgeItem> items, PurgeTotals totals, byte[] codeHash, DateTimeOffset codeUntil)
    {
        using var connection = _database.Connection();
        connection.Open();
        using var transaction = connection.BeginTransaction();
        var plans = Plans(connection, "WHERE plugin_id = @Id FOR UPDATE", plugin, transaction).ToList();

        if (plans.Any(plan => plan.State == PurgeState.Running || plan.Removal == removal && !plan.CanBeMadeAgain)) {
            return false;
        }

        connection.Execute($"UPDATE plugin_purges SET state = 'cancelled', code_hash = NULL, reason_code = @code, reason = @Text, changed_at = UTC_TIMESTAMP() WHERE plugin_id = @Id AND removal <> @removal AND state IN ('planned', 'failed') AND begun = 0",
            new { plugin.Id, removal, code = PluginReason.Word(Replaced.Code), Replaced.Text }, transaction);
        connection.Execute($"DELETE FROM plugin_purges {OnePlan}", new { plugin.Id, removal }, transaction);
        connection.Execute("INSERT INTO plugin_purges (plugin_id, removal, install, state, code_hash, code_until, reason, totals, made_at, changed_at) "
            + "VALUES (@Id, @removal, @Install, 'planned', @codeHash, @codeUntil, '', @totals, UTC_TIMESTAMP(), UTC_TIMESTAMP())",
            new { plugin.Id, plugin.Install, removal, codeHash, codeUntil, totals = JsonSerializer.Serialize(totals) }, transaction);

        // What stays needs no more work, so the purge is done with it from the start.
        connection.Execute("INSERT INTO plugin_purge_items (plugin_id, removal, position, kind, name, target_id, count, reason_code, reason, uses, is_aside, done_at) "
            + "VALUES (@Id, @removal, @position, @kind, @Name, @Target, @Count, @code, @Text, @uses, @IsAside, IF(@Goes, NULL, UTC_TIMESTAMP()))",
            items.Select((item, position) => new
            {
                plugin.Id,
                removal,
                position,
                kind = PurgeItem.Word(item.Kind),
                item.Name,
                item.Target,
                item.Count,
                code = PluginReason.Word(item.Keep.Code),
                item.Keep.Text,
                uses = JsonSerializer.Serialize(item.Uses),
                item.IsAside,
                item.Goes,
            }), transaction);
        transaction.Commit();

        return true;
    }

    public PurgePlan? Plan(string id, string removal)
    {
        using var connection = _database.Connection();

        return Plans(connection, OnePlan, new { Id = id, removal }).SingleOrDefault();
    }

    /// <summary>The purges that an emulator started and did not finish.</summary>
    public IReadOnlyList<PurgePlan> Running()
    {
        using var connection = _database.Connection();

        return Plans(connection, "WHERE state = 'running'", null).ToList();
    }

    /// <summary>The plugins with a purge that is over and could not remove everything, with the lowest installation number of each.</summary>
    public IReadOnlyDictionary<string, long> Unfinished()
    {
        using var connection = _database.Connection();

        return connection.Query<(string Plugin, long Install)>($"SELECT plugin_id, MIN(install) FROM plugin_purges WHERE {IsUnfinished} GROUP BY plugin_id")
            .ToDictionary(plan => plan.Plugin, plan => plan.Install, StringComparer.Ordinal);
    }

    /// <summary>The names under which unfinished purges of the plugin moved its folders aside.</summary>
    public IReadOnlyList<string> LeftAside(string id)
    {
        using var connection = _database.Connection();

        return connection.Query<string>($"SELECT aside FROM plugin_purges WHERE plugin_id = @id AND aside <> '' AND {IsUnfinished}", new { id }).ToList();
    }

    private static IEnumerable<PurgePlan> Plans(IDbConnection connection, string which, object? values, IDbTransaction? transaction = null) =>
        connection.Query<PlanRow>("SELECT plugin_id AS Id, removal AS Removal, install AS Install, state AS State, begun AS Begun, code_hash AS CodeHash, code_until AS CodeUntil, reason_code AS ReasonCode, "
                + $"reason AS Reason, totals AS Totals FROM plugin_purges {which}", values, transaction)
            .Select(row => new PurgePlan(new(row.Id, row.Install), row.Removal, Enum.Parse<PurgeState>(row.State, ignoreCase: true), row.Begun, new(CodeOf(row.ReasonCode), row.Reason),
                JsonSerializer.Deserialize<PurgeTotals>(row.Totals) ?? new(), row.CodeHash, row.CodeUntil ?? DateTimeOffset.MinValue));

    /// <summary>The things that a plan names, in the order in which the purge takes them.</summary>
    public IReadOnlyList<PurgeItem> Items(PurgePlan plan)
    {
        using var connection = _database.Connection();

        return connection.Query<ItemRow>("SELECT position AS Position, kind AS Kind, name AS Name, target_id AS Target, count AS Count, reason_code AS ReasonCode, reason AS Reason, uses AS Uses, removed AS Removed, is_aside AS IsAside, "
                + $"done_at IS NOT NULL AS Done FROM plugin_purge_items {OnePlan} ORDER BY position", new { plan.Plugin.Id, removal = plan.Removal })
            .Select(row => new PurgeItem(Enum.Parse<PurgeKind>(row.Kind.Replace("_", ""), ignoreCase: true), row.Name, row.Count)
            {
                Position = row.Position,
                Target = row.Target,
                Keep = row.ReasonCode.Length == 0 ? PluginReason.None : new(CodeOf(row.ReasonCode), row.Reason),
                Uses = JsonSerializer.Deserialize<List<PurgeUse>>(row.Uses) ?? [],
                Removed = row.Removed,
                Done = row.Done,
                IsAside = row.IsAside,
            }).ToList();
    }

    /// <summary>
    /// Ends a plan that has not deleted anything, in one statement, so it meets the first delete before or after and never halfway.
    /// A number without a plan is noted too: its plan can still be on its way.
    /// </summary>
    public void Cancel(string id, string removal)
    {
        using var connection = _database.Connection();
        connection.Execute("INSERT INTO plugin_purges (plugin_id, removal, install, state, reason_code, reason, totals, made_at, changed_at) "
            + "VALUES (@id, @removal, 0, 'cancelled', @code, @Text, '{}', UTC_TIMESTAMP(), UTC_TIMESTAMP()) ON DUPLICATE KEY UPDATE "
            + "code_hash = NULL, reason_code = IF(begun OR state = 'cancelled', reason_code, @code), reason = IF(begun OR state = 'cancelled', reason, @Text), changed_at = UTC_TIMESTAMP(), state = IF(begun, state, 'cancelled')",
            new { id, removal, code = PluginReason.Word(Cancelled.Code), Cancelled.Text });
    }

    private static string Word(PurgeState state) => state.ToString().ToLowerInvariant();

    private static ReasonCode CodeOf(string word) => word.Length == 0 ? ReasonCode.None : Enum.TryParse<ReasonCode>(word.Replace("_", ""), ignoreCase: true, out var code) ? code : ReasonCode.EmulatorError;

    private sealed class PlanRow
    {
        public string Id { get; set; } = "";
        public string Removal { get; set; } = "";
        public long Install { get; set; }
        public string State { get; set; } = "";
        public bool Begun { get; set; }
        public byte[]? CodeHash { get; set; }
        public DateTimeOffset? CodeUntil { get; set; }
        public string ReasonCode { get; set; } = "";
        public string Reason { get; set; } = "";
        public string Totals { get; set; } = "";
    }

    private sealed class ItemRow
    {
        public int Position { get; set; }
        public string Kind { get; set; } = "";
        public string Name { get; set; } = "";
        public long Target { get; set; }
        public long Count { get; set; }
        public string ReasonCode { get; set; } = "";
        public string Reason { get; set; } = "";
        public string Uses { get; set; } = "";
        public long Removed { get; set; }
        public bool Done { get; set; }
        public bool IsAside { get; set; }
    }
}
