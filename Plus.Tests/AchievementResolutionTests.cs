using Dapper;
using MySqlConnector;
using Plus.HabboHotel.Achievements;
using Plus.HabboHotel.Achievements.Resolutions;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.DataFormat;
using Xunit;

namespace Plus.Tests;

[Collection(CampaignFeatureCollection.Name)]
public sealed class AchievementResolutionTests(CampaignFeatureTables tables)
{
    private static readonly DateTimeOffset Now = new(2040, 2, 3, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(0, 1, 1)]
    [InlineData(1, 1, 3)]
    [InlineData(0, 2, 3)]
    [InlineData(3, 2, 7)]
    [InlineData(7, 1, null)]
    public void TheTargetIsSomeLevelsAboveThePlayer(int level, int levels, int? expected)
    {
        var achievement = new Achievement { GroupName = "ACH_Test" };

        foreach (var number in new[] { 1, 3, 7 }) {
            achievement.AddLevel(new(number, 0, 0, number * 10));
        }

        Assert.Equal(expected, new ResolutionFurni(30, levels, ["ACH_Test"]).Target(achievement, level)?.Level);
    }

    [Theory]
    [InlineData("", "0\tACH_0\t\t")]
    [InlineData("3", "0\tACH_0\t\t")]
    [InlineData("2\tACH_Login5\tPlayer\t3-2-2040", "2\tACH_Login5\tPlayer\t3-2-2040")]
    public void TheFurniKeepsItsFourValues(string stored, string expected)
    {
        var definition = new ItemDefinition { ItemName = "res", InteractionType = InteractionType.AchievementResolution };

        Assert.Equal(expected, Assert.IsType<AchievementResolutionDataFormat>(FurniExtraData.Load(definition, stored, keepLegacy: true)).Serialize());
    }

    [FoundationRuntimeDatabaseFact]
    public void EveryResolutionFurniOffersAchievementsThatExist() => Run((store, connection) =>
    {
        foreach (var name in connection.Query<string>("SELECT item_name FROM furniture WHERE interaction_type = 'achievement_resolution'")) {
            Assert.NotEmpty(store.FindFurni(name)!.Achievements);
        }

        Assert.Equal(5, connection.QuerySingle<int>("SELECT COUNT(*) FROM furniture WHERE interaction_type = 'achievement_resolution'"));
        Assert.Empty(connection.Query<string>("SELECT group_name FROM resolution_achievements WHERE group_name NOT IN (SELECT group_name FROM achievements)"));
        Assert.Null(store.FindFurni("throne"));
    });

    [FoundationRuntimeDatabaseFact]
    public void APlayerTakesAnAchievementOneTimeAndOnlyInAnOwnFurni() => Run((store, connection) =>
    {
        Assert.True(store.Start(Challenge(501, 1), "one", Now));
        Assert.False(store.Start(Challenge(502, 1), "two", Now));
        Assert.False(store.Start(Challenge(503, 1, "ACH_Other"), "three", Now));

        Assert.Equal(["ACH_Login"], store.GroupsInProgress(1, Now));
        Assert.Equal(Challenge(501, 1), store.Find(501));
        Assert.Equal(["one", "", ""], connection.Query<string>("SELECT extra_data FROM items ORDER BY id"));
        Assert.True(store.Start(Challenge(502, 1), "two", Now.AddDays(31)));
    });

    [FoundationRuntimeDatabaseFact]
    public void OnlyARunningChallengeOfAnOwnedFurniIsReached() => Run((store, connection) =>
    {
        store.Start(Challenge(501, 1), "one", Now);

        Assert.Empty(store.FindReached(1, "ACH_Login", 4, Now));
        Assert.Empty(store.FindReached(1, "ACH_Login", 5, Now.AddDays(31)));
        Assert.Empty(store.FindReached(2, "ACH_Login", 5, Now));
        Assert.Equal([new ReachedResolution(501, 0, 5)], store.FindReached(1, "ACH_Login", 6, Now));

        connection.Execute("UPDATE items SET user_id = 2 WHERE id = 501");
        Assert.Empty(store.FindReached(1, "ACH_Login", 6, Now));

        store.End(501, "done");
        Assert.Null(store.Find(501));
        Assert.Equal("done", connection.QuerySingle<string>("SELECT extra_data FROM items WHERE id = 501"));
    });

    private static Resolution Challenge(uint itemId, int userId, string group = "ACH_Login") => new(itemId, userId, group, 5, Now.AddDays(30));

    private void Run(Action<ResolutionStore, MySqlConnection> test)
    {
        var connection = tables.Reset(2);
        connection.Execute("DELETE FROM items; INSERT INTO items (id, user_id, base_item, extra_data) SELECT 501, 1, id, '' FROM furniture WHERE item_name = 'ny2013_res'; " +
            "INSERT INTO items (id, user_id, base_item, extra_data) SELECT 502, 1, id, '' FROM furniture WHERE item_name = 'ny2013_res'; " +
            "INSERT INTO items (id, user_id, base_item, extra_data) SELECT 503, 2, id, '' FROM furniture WHERE item_name = 'ny2013_res'");
        test(new(tables.Database), connection);
    }
}
