using System.Data;
using Dapper;
using MySqlConnector;
using Plus.Database;
using Plus.HabboHotel.Navigator;
using Xunit;

namespace Plus.Tests;

public sealed class NavigatorSearchStoreMariaDbTests
{
    [FoundationSchemaDatabaseFact]
    public void EachFilterMatchesRoomsJustLikeHabbo()
    {
        var serverConnection = Environment.GetEnvironmentVariable("ROOM_COMPONENT_DATABASE")!;
        var schema = "navigator_search_tests_" + Guid.NewGuid().ToString("N");
        using var server = new MySqlConnection(serverConnection);
        server.Execute($"CREATE DATABASE `{schema}` CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci");

        try {
            var database = new RawDatabase(new MySqlConnectionStringBuilder(serverConnection) { Database = schema }.ConnectionString);
            using var connection = database.Connection();
            connection.Execute("""
                CREATE TABLE users (id INT PRIMARY KEY, username VARCHAR(50) NOT NULL);
                CREATE TABLE rooms (id INT UNSIGNED PRIMARY KEY, caption VARCHAR(100) NOT NULL, owner INT NOT NULL,
                    state ENUM('open','locked','password','invisible') NOT NULL DEFAULT 'open', users_now INT NOT NULL DEFAULT 0, tags VARCHAR(100) NOT NULL DEFAULT '');
                CREATE TABLE `groups` (id INT PRIMARY KEY, name VARCHAR(50) NOT NULL, room_id INT UNSIGNED NOT NULL);
                INSERT INTO users VALUES (1,'Objecto'),(2,'Objectoo'),(3,'Labradors'),(4,'Cool');
                INSERT INTO rooms (id, caption, owner, state, users_now, tags) VALUES
                    (1,'Wired lab',1,'open',0,''),
                    (2,'Objectoo''s room',2,'open',5,''),
                    (3,'[Wired Games] P3',3,'open',9,'game,wired'),
                    (4,'Collaboration hub',3,'open',3,'wiredgames'),
                    (5,'Hidden lab',1,'invisible',50,'wired'),
                    (6,'bobba',4,'open',0,'labradors'),
                    (7,'cool',3,'open',1,''),
                    (8,'GF1 group lab',1,'locked',2,'');
                INSERT INTO `groups` VALUES (1,'GF1 lab',8),(2,'Labyrinth',3),(3,'Collab',4);
                """);
            var store = new NavigatorSearchStore(database);
            uint[] Find(NavigatorSearchFilter filter, string text, int limit = 13) => store.Search(new(filter, text), limit, new HashSet<int>()).ToArray();

            Assert.Equal(new uint[] { 8, 1 }, Find(NavigatorSearchFilter.Owner, "OBJECTO"));
            Assert.Empty(Find(NavigatorSearchFilter.Owner, "objec"));

            Assert.Equal(new uint[] { 8, 1 }, Find(NavigatorSearchFilter.RoomName, "LAB"));
            Assert.Equal(new uint[] { 3, 1 }, Find(NavigatorSearchFilter.RoomName, "wired"));
            Assert.Equal(new uint[] { 2 }, Find(NavigatorSearchFilter.RoomName, "Objecto"));
            Assert.Equal(new uint[] { 4 }, Find(NavigatorSearchFilter.RoomName, "collab"));
            Assert.Empty(Find(NavigatorSearchFilter.RoomName, "laboration"));
            Assert.Equal(new uint[] { 3 }, Find(NavigatorSearchFilter.RoomName, "[wired"));

            Assert.Equal(new uint[] { 3 }, Find(NavigatorSearchFilter.Tag, "WIRED"));
            Assert.Empty(Find(NavigatorSearchFilter.Tag, "wir"));

            Assert.Equal(new uint[] { 3, 8 }, Find(NavigatorSearchFilter.Group, "lab"));
            Assert.Equal(new uint[] { 4 }, Find(NavigatorSearchFilter.Group, "collab"));
            Assert.Empty(Find(NavigatorSearchFilter.Group, "ab"));

            Assert.Equal(new uint[] { 8, 1, 2 }, Find(NavigatorSearchFilter.Anything, "Objecto"));
            Assert.Equal(new uint[] { 6, 7 }, Find(NavigatorSearchFilter.Anything, "cool"));
            Assert.Equal(new uint[] { 3, 4, 7, 6 }, Find(NavigatorSearchFilter.Anything, "Labradors"));
            Assert.Equal(new uint[] { 3 }, Find(NavigatorSearchFilter.Anything, "game"));

            Assert.Equal(new uint[] { 8 }, Find(NavigatorSearchFilter.Owner, "Objecto", 1));
            Assert.Equal(new uint[] { 2 }, store.Search(new(NavigatorSearchFilter.Anything, "Objecto"), 1, new HashSet<int> { 1, 3 }));
            Assert.Empty(Find(NavigatorSearchFilter.RoomName, "%"));
            Assert.Empty(Find(NavigatorSearchFilter.RoomName, "("));
        }
        finally {
            server.Execute($"DROP DATABASE IF EXISTS `{schema}`");
        }
    }

    private sealed class RawDatabase(string connectionString) : IDatabase
    {
        public IDbConnection Connection() => new MySqlConnection(connectionString);
        public bool IsConnected() => true;
    }
}
