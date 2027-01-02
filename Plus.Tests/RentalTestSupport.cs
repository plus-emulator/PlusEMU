using Dapper;
using MySqlConnector;

namespace Plus.Tests;

internal static class RentalTestSupport
{
    /// <summary>Applies the rental migration to a schema that was imported before it. Running it again changes nothing.</summary>
    internal static void Migrate(MySqlConnection connection) => Apply(connection, "224_Rentals.sql");

    internal static void Apply(MySqlConnection connection, string migration) =>
        connection.Execute(File.ReadAllText(HabbiconPacketTests.Repo("Database/Migrations/" + migration)));

    internal static uint Furniture(MySqlConnection connection, string itemName) =>
        connection.QuerySingle<uint>("SELECT id FROM furniture WHERE item_name = @itemName ORDER BY id LIMIT 1", new { itemName });

    internal sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
