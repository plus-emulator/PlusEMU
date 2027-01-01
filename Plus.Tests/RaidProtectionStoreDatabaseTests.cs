using Dapper;
using MySqlConnector;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.Raids;
using Xunit;

namespace Plus.Tests;

[Collection("Foundation runtime database")]
public sealed class RaidProtectionStoreDatabaseTests
{
    private const uint RoomId = 900;
    private static readonly DateTimeOffset Now = new(2040, 1, 2, 3, 4, 5, TimeSpan.Zero);

    [FoundationRuntimeDatabaseFact]
    public Task ChoicesAndTheLastRaidAreSavedPerRoom() => Run((store, _) =>
    {
        Assert.Equal(new SavedRaidProtection(RaidProtectionSettings.Default, null), store.Load(RoomId));

        store.SaveRaid(RoomId, Now);
        Assert.Equal(new SavedRaidProtection(RaidProtectionSettings.Default, Now), store.Load(RoomId));

        var settings = new RaidProtectionSettings(true, RaidSensitivity.High, RaidAction.Kick, 604800, true, 10800, RaidSensitivity.Low);
        store.Save(RoomId, settings);
        Assert.Equal(new SavedRaidProtection(settings, Now), store.Load(RoomId));
        Assert.Equal(RaidProtectionSettings.Default, store.Load(RoomId + 1).Settings);

        return Task.CompletedTask;
    });

    [FoundationRuntimeDatabaseFact]
    public Task AnEarlierStayMakesARegularVisitor() => Run(async (store, connection) =>
    {
        Visit(connection, 1, Now.AddDays(-2), 300);
        Visit(connection, 2, Now.AddDays(-2), 10);
        Visit(connection, 3, Now, 300);
        Visit(connection, 4, Now.AddHours(-1), 300);
        Visit(connection, 5, Now.AddDays(-60), 300);

        var regulars = await store.FindRegulars(RoomId, [1, 2, 3, 4, 5, 6], Now, Now.AddHours(-1).AddSeconds(5));

        Assert.Equal([1], regulars);
    });

    private static Task Run(Func<RaidProtectionStore, MySqlConnection, Task> test) => FoundationRuntimeDatabase.Run(async (database, connection) =>
    {
        // The second run proves that the migration can run again.
        for (var run = 0; run < 2; run++) {
            await connection.ExecuteAsync(await File.ReadAllTextAsync(HabbiconPacketTests.Repo("Database/Migrations/223_RaidProtection.sql")));
        }

        await connection.ExecuteAsync("INSERT INTO users (id, username) VALUES (1,'a'),(2,'b'),(3,'c'),(4,'d'),(5,'e'),(6,'f')");
        await connection.ExecuteAsync("INSERT INTO rooms (id, owner, model_name) VALUES (900, 1, 'model_a'), (901, 1, 'model_a')");
        await test(new RaidProtectionStore(database), connection);
    });

    private static void Visit(MySqlConnection connection, int userId, DateTimeOffset at, int seconds) =>
        connection.Execute("INSERT INTO user_roomvisits (user_id, room_id, entry_timestamp, exit_timestamp) VALUES (@userId, 900, @at, @left)",
            new { userId, at = at.UtcDateTime, left = at.UtcDateTime.AddSeconds(seconds) });
}
