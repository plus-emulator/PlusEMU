using System.Data;
using Dapper;
using MySqlConnector;
using Plus.Database;
using Plus.HabboHotel.Items.Wired.Ui;
using Xunit;

namespace Plus.Tests;

public sealed class WiredUiWindowStoreDatabaseTests
{
    [RoomComponentDatabaseFact]
    public void EveryWindowTypeLoadsBackAsSaved()
    {
        var server = Environment.GetEnvironmentVariable("ROOM_COMPONENT_DATABASE")!;
        var schema = "wired_ui_store_" + Guid.NewGuid().ToString("N");
        using var setup = new MySqlConnection(server);
        setup.Execute($"CREATE DATABASE `{schema}`");

        try {
            var database = new RawDatabase(new MySqlConnectionStringBuilder(server) { Database = schema }.ConnectionString);

            using (var connection = database.Connection()) {
                connection.Execute("CREATE TABLE wired_item_configurations (item_id INT UNSIGNED NOT NULL PRIMARY KEY, box_name VARCHAR(100) NOT NULL, "
                    + "schema_version INT NOT NULL, configuration LONGTEXT NOT NULL)");
            }

            var store = new DatabaseWiredUiWindowStore(database);
            WiredUiWindow[] windows =
            [
                new(1, "g", "Hi", new WiredUiNotification("Body", "Ok")),
                new(2, "", "", new WiredUiWarning("", "Go", "Back")),
                new(3, "", "", new WiredUiConfirmation("Sure?", "Yes", "No")),
                new(4, "", "Keys", new WiredUiKeyboard([37, 81], true, false)),
                new(5, "", "Pick", new WiredUiCutscene("q1", [new("a", "Left"), new("", "Right")]))
            ];

            foreach (var window in windows) {
                store.Save(window, "wf_ui_" + window.Type);
            }

            foreach (var window in windows) {
                var loaded = store.Load(window.FurniId);
                Assert.NotNull(loaded);
                Assert.Equal(Describe(window), Describe(loaded));
            }
        }
        finally {
            setup.Execute($"DROP DATABASE `{schema}`");
        }
    }

    private static string Describe(WiredUiWindow window) => window.Content switch
    {
        WiredUiKeyboard keyboard => $"{window} [{string.Join(',', keyboard.Keys)}]",
        WiredUiCutscene cutscene => $"{window} [{string.Join(',', cutscene.Options)}]",
        _ => window.ToString()
    };

    private sealed class RawDatabase(string connectionString) : IDatabase
    {
        public IDbConnection Connection() => new MySqlConnection(connectionString);
        public bool IsConnected() => true;
    }
}
