using Dapper;
using MySqlConnector;
using Plus.HabboHotel.Rooms;
using Xunit;

namespace Plus.Tests;

public sealed class RoomRightsStoreDatabaseTests
{
    [RoomComponentDatabaseFact]
    public void OnlyTheOwnersRoomsWhereAnotherUserHasRightsAreListed()
    {
        var server = Environment.GetEnvironmentVariable("ROOM_COMPONENT_DATABASE")!;
        var schema = "room_rights_" + Guid.NewGuid().ToString("N");
        using var root = new MySqlConnection(server);
        root.Execute($"CREATE DATABASE `{schema}` CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci");

        try {
            var database = new HabbiconDatabaseTests.TestDatabase(new MySqlConnectionStringBuilder(server) { Database = schema }.ConnectionString);

            using (var connection = database.Connection()) {
                connection.Execute("CREATE TABLE rooms (id INT UNSIGNED PRIMARY KEY, owner INT NOT NULL); " +
                                   "CREATE TABLE room_rights (room_id INT UNSIGNED NOT NULL, user_id INT NOT NULL); " +
                                   "INSERT INTO rooms VALUES (1, 7), (2, 7), (3, 7), (4, 8); INSERT INTO room_rights VALUES (1, 9), (1, 10), (3, 7), (4, 9)");
            }

            Assert.Equal([1u], new RoomRightsStore(database).RoomsWithRights(7));
        }
        finally {
            root.Execute($"DROP DATABASE `{schema}`");
        }
    }
}
