using System.Data;
using Dapper;
using Plus.Database;
using Plus.Plugin.Protocol;

namespace Plus.Plugins;

/// <summary>One installation of a plugin.</summary>
/// <param name="Install">The number that the start list and the marker of the folder have, or 0 for a plugin that the owner uploaded.</param>
internal readonly record struct PluginInstallation(string Id, long Install);

/// <summary>Adds the furniture rows that plugins declare to the table <c>furniture</c>.</summary>
internal sealed class PluginFurnitureRows(IDatabase database)
{
    /// <summary>Sprite ids of plugin rows start here, far above the ids of the furni that an owner imports, so the two never meet.</summary>
    public const int FirstSpriteId = 900_000_000;

    // Plugins that start together add rows at the same time. One at a time, they cannot meet on the same sprite id or lock each other.
    private readonly Lock _gate = new();

    /// <summary>
    /// Adds the row when the hotel has no furni with its item name, and returns the new row. Null when the name is taken.
    /// The record of who added it is written in the same transaction, with the id that the database gave the row.
    /// The new row gets the next free sprite id of its kind from <see cref="FirstSpriteId"/> up, so the owner can give the client a furni with that id.
    /// </summary>
    public DataTable? Add(PluginInstallation plugin, FurniRowSpec row)
    {
        lock (_gate) {
            return AddAlone(plugin, row);
        }
    }

    private DataTable? AddAlone(PluginInstallation plugin, FurniRowSpec row)
    {
        using var connection = database.Connection();
        connection.Open();
        using var transaction = connection.BeginTransaction();
        var values = new
        {
            row.ItemName,
            row.PublicName,
            Type = row.Kind == 1 ? "i" : "s",
            row.Width,
            row.Length,
            row.CanStack,
            row.CanSit,
            row.CanWalk,
            row.InteractionName,
            Before = FirstSpriteId - 1,
        };

        if (connection.ExecuteScalar<long?>("SELECT id FROM furniture WHERE item_name = @ItemName LIMIT 1 FOR UPDATE", values, transaction) != null) {
            return null;
        }

        var id = connection.ExecuteScalar<long>("INSERT INTO furniture (item_name, public_name, type, width, length, can_stack, can_sit, is_walkable, interaction_type, sprite_id) "
            + "SELECT @ItemName, @PublicName, @Type, @Width, @Length, @CanStack, @CanSit, @CanWalk, @InteractionName, GREATEST(COALESCE(MAX(sprite_id), 0), @Before) + 1 "
            + "FROM furniture WHERE type = @Type; SELECT LAST_INSERT_ID()", values, transaction);
        connection.Execute("INSERT INTO plugin_records (kind, target_id, name, plugin_id, install, made_at) VALUES ('furniture', @Row, @ItemName, @Id, @Install, UTC_TIMESTAMP())",
            new { Row = id, row.ItemName, plugin.Id, plugin.Install }, transaction);
        var added = new DataTable();

        using (var reader = connection.ExecuteReader("SELECT * FROM furniture WHERE id = @id", new { id }, transaction)) {
            added.Load(reader);
        }

        transaction.Commit();

        return added;
    }
}
