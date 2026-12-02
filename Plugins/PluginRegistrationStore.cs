using Dapper;
using Microsoft.Extensions.Logging;
using Plus.Core;
using Plus.Database;

namespace Plus.Plugins;

/// <summary>
/// The rows of plugin registrations in the table <c>plugin_registrations</c>. At boot it fills the Wired registry and the furni table of plugins,
/// before the furniture definitions load, so furni of plugin boxes are Wired boxes and furni of plugin balls are balls before any plugin process runs.
/// </summary>
internal sealed class PluginRegistrationStore(IDatabase database, ILogger<PluginRegistrationStore> logger) : IPluginRegistrationStore, IStartable
{
    public int StartOrder => 5;

    public Task Start()
    {
        try {
            var registrations = PluginRegistrations.Fill(Load());

            if (registrations > 0) {
                logger.LogInformation("Plugin Wired boxes, interactions and balls -> {Registrations} loaded", registrations);
            }
        }
        catch (Exception e) {
            // The hotel starts without the kept registrations rather than not at all. Their furni load as unknown boxes or plain furni until a plugin registers them.
            logger.LogError(e, "The registrations of plugins could not be read");
        }

        return Task.CompletedTask;
    }

    public IReadOnlyList<PluginRegistrationRow> Load()
    {
        using var connection = database.Connection();

        return connection.Query<Row>("SELECT name AS Name, plugin_id AS PluginId, kind AS Kind, editor_way AS EditorWay, editor_code AS EditorCode, "
                + "definition AS Definition FROM plugin_registrations")
            .Select(row => new PluginRegistrationRow(row.Name, row.PluginId, row.Kind, row.EditorWay, row.EditorCode, row.Definition))
            .ToList();
    }

    public void Save(PluginRegistrationRow row)
    {
        using var connection = database.Connection();
        connection.Execute("INSERT INTO plugin_registrations (name, plugin_id, kind, editor_way, editor_code, definition, first_seen, last_seen) "
            + "VALUES (@Name, @PluginId, @Kind, @EditorWay, @EditorCode, @Definition, UTC_TIMESTAMP(), UTC_TIMESTAMP()) ON DUPLICATE KEY UPDATE "
            + "plugin_id = @PluginId, kind = @Kind, editor_way = @EditorWay, editor_code = @EditorCode, definition = @Definition, last_seen = UTC_TIMESTAMP()", row);
    }

    public int Forget(string pluginId)
    {
        using var connection = database.Connection();

        return connection.Execute("DELETE FROM plugin_registrations WHERE plugin_id = @PluginId", new { PluginId = pluginId });
    }

    private sealed class Row
    {
        public string Name { get; set; } = "";
        public string PluginId { get; set; } = "";
        public string Kind { get; set; } = "";
        public int EditorWay { get; set; }
        public int EditorCode { get; set; }
        public string Definition { get; set; } = "";
    }
}
