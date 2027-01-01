using Dapper;
using MySqlConnector;
using Plus.Database;
using Xunit;

namespace Plus.Tests;

[CollectionDefinition(Name)]
public sealed class CampaignFeatureCollection : ICollectionFixture<CampaignFeatureTables>
{
    public const string Name = "Campaign features";
}

/// <summary>One database with the newest campaign tables for every test of the campaign features. Each test starts with an empty live campaign.</summary>
public sealed class CampaignFeatureTables : IAsyncLifetime
{
    internal const int LiveCampaign = 9001;

    private static readonly string[] Migrations = ["226_CommunityGoals.sql", "227_DailyQuests.sql", "228_ResolutionsAndTreasureHunts.sql"];

    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _done = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Task _running = Task.CompletedTask;

    internal IDatabase Database { get; private set; } = null!;
    internal MySqlConnection Connection { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        if (new FoundationRuntimeDatabaseFactAttribute().Skip != null) {
            return;
        }

        _running = FoundationRuntimeDatabase.Run(async (database, connection) =>
        {
            Database = database;
            Connection = connection;

            foreach (var migration in Migrations.Concat(Migrations)) {
                await connection.ExecuteAsync(await File.ReadAllTextAsync(HabbiconPacketTests.Repo("Database/Migrations/" + migration)));
            }

            _ready.SetResult();
            await _done.Task;
        });
        await await Task.WhenAny(_running, _ready.Task);
    }

    public Task DisposeAsync()
    {
        _done.TrySetResult();

        return _running;
    }

    internal MySqlConnection Reset(int users)
    {
        Connection.Execute("DELETE FROM campaigns WHERE id = @LiveCampaign; DELETE FROM rooms; DELETE FROM users; " +
                           "INSERT INTO campaigns (id, code, enabled) VALUES (@LiveCampaign, 'live', 1)", new { LiveCampaign });

        foreach (var id in Enumerable.Range(1, users)) {
            Connection.Execute("INSERT INTO users (id, username, look) VALUES (@id, @name, @look)", new { id, name = "Player" + id, look = "hd-180-" + id });
        }

        return Connection;
    }
}
