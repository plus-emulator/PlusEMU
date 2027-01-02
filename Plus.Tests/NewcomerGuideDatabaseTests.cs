using Dapper;
using MySqlConnector;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Users.Newcomers.Gifts;
using Plus.HabboHotel.Users.Newcomers.Guide;
using Xunit;

namespace Plus.Tests;

public sealed class NewcomerGuideDatabaseTests
{
    private static readonly DateTimeOffset Now = new(2040, 2, 3, 12, 0, 0, TimeSpan.Zero);

    [FoundationRuntimeDatabaseFact]
    public Task TheThreeDaysAreCompleteAndTheirFurniExist() => FoundationRuntimeDatabase.Run((database, connection) =>
    {
        Migrate(connection);
        Migrate(connection);
        var journeys = new NewcomerJourneyStore(database);
        var gifts = new NewcomerGiftStore(database, new ItemFactory());

        Assert.Equal([1, 2, 3, null], new int?[] { journeys.DayAfter(0), journeys.DayAfter(1), journeys.DayAfter(2), journeys.DayAfter(3) });

        for (var day = 1; day <= 3; day++) {
            var script = journeys.Script(day)!;
            var open = gifts.Open(7, day);
            Assert.NotEmpty(script.Greeting);
            Assert.Equal(open.Select(step => step.Step), script.Steps.Where(step => step.Lines.Any(line => line.Kind == NewcomerLineKind.Gift)).Select(step => step.Step));
            Assert.All(open.SelectMany(step => step.Gifts), gift => Assert.NotEmpty(gift.Products));
        }

        Assert.Null(journeys.Script(4));
        Assert.Equal([new(NewcomerChoiceKind.Proceed, "${generic.proceed}", "", null), new(NewcomerChoiceKind.Tour, "", "", null)], journeys.Script(1)!.Steps[0].Choices);
        Assert.Equal(new NewcomerGuideLine(NewcomerLineKind.Point, "INVENTORY", 1), journeys.Script(1)!.Steps[1].Lines[2]);
        Assert.Equal("${avatar.widget.nux.get.gift.d2s1g1}", gifts.Open(7, 2)[0].Gifts[0].MenuText);
        Assert.Equal(new NewcomerGiftProduct(NewcomerRewardKind.Club, "", "tooltip.habboclub", "", 3), Assert.Single(gifts.Open(7, 2)[1].Gifts[0].Products));
        Assert.Empty(connection.Query<string>("SELECT reward FROM newcomer_gift_products LEFT JOIN furniture ON furniture.item_name = reward WHERE kind = 'furni' AND furniture.id IS NULL"));
        Assert.Equal("1", connection.QuerySingle<string>("SELECT value FROM server_settings WHERE `key` = 'newcomers.guide_enabled'"));
        Assert.Equal("0", connection.QuerySingle<string>("SELECT value FROM server_settings WHERE `key` = 'newcomers.old_player_gifts'"));

        return Task.CompletedTask;
    });

    [FoundationRuntimeDatabaseFact]
    public Task TheProgressOfAPlayerIsKept() => FoundationRuntimeDatabase.Run((database, connection) =>
    {
        Migrate(connection);
        AddPlayer(connection);
        var store = new NewcomerJourneyStore(database);
        Assert.Null(store.Find(7));

        Assert.True(store.Start(7, new() { OpensOn = new(2040, 2, 3) }));
        Assert.False(store.Start(7, new() { Day = 9, OpensOn = new(2040, 2, 3) }));
        store.Save(7, new() { Day = 2, Step = 3, Line = 4, OpensOn = new(2040, 2, 4), HasGuide = false, IsFinished = true });

        var journey = store.Find(7)!;
        Assert.Equal((2, 3, 4, new DateOnly(2040, 2, 4), false, true), (journey.Day, journey.Step, journey.Line, journey.OpensOn, journey.HasGuide, journey.IsFinished));

        return Task.CompletedTask;
    });

    [FoundationRuntimeDatabaseFact]
    public Task AGiftIsHandedOverOnce() => FoundationRuntimeDatabase.Run((database, connection) =>
    {
        Migrate(connection);
        AddPlayer(connection);
        var store = new NewcomerGiftStore(database, new ItemFactory());
        var fridge = new ItemDefinition { Id = connection.QuerySingle<uint>("SELECT id FROM furniture WHERE item_name = 'fridge'"), ItemName = "fridge" };
        var order = new NewcomerGiftOrder(7, "Newbie", 1, 2, 1, [(fridge, 2)], [new(1, "4", "FFFFFF", "Whiskers")], ["NUX1"], 3, Now);

        var grants = Enumerable.Range(0, 6).AsParallel().WithDegreeOfParallelism(6).Select(_ => store.Claim(order)).ToList();

        var grant = Assert.Single(grants.OfType<NewcomerGrant>());
        Assert.Equal((2, 1, 1, 3), (grant.Furni.Count, grant.Pets.Count, grant.Badges.Count, grant.ClubDays));
        Assert.Equal(2, connection.QuerySingle<int>("SELECT COUNT(*) FROM items WHERE user_id = 7"));
        Assert.Equal("1 4 FFFFFF", connection.QuerySingle<string>("SELECT CONCAT_WS(' ', type, race, color) FROM bots JOIN bots_petdata USING (id) WHERE user_id = 7 AND name = 'Whiskers'"));
        Assert.Equal("NUX1", connection.QuerySingle<string>("SELECT badge_id FROM user_badges WHERE user_id = 7"));
        Assert.Equal(Now.AddDays(3).UtcDateTime, connection.QuerySingle<DateTime>("SELECT expires_at FROM user_club_memberships WHERE user_id = 7"));
        Assert.Empty(store.Open(7, 1));
        Assert.Single(store.Open(8, 1));

        return Task.CompletedTask;
    });

    [FoundationRuntimeDatabaseFact]
    public Task AGiftThatFailsLeavesTheStepOpenAndNothingBehind() => FoundationRuntimeDatabase.Run((database, connection) =>
    {
        Migrate(connection);
        AddPlayer(connection);
        var store = new NewcomerGiftStore(database, new ItemFactory());
        var fridge = new ItemDefinition { Id = connection.QuerySingle<uint>("SELECT id FROM furniture WHERE item_name = 'fridge'"), ItemName = "fridge" };
        connection.Execute("RENAME TABLE bots_petdata TO bots_petdata_gone");

        Assert.ThrowsAny<Exception>(() => store.Claim(new(7, "Newbie", 1, 2, 1, [(fridge, 1)], [new(1, "4", "FFFFFF", "Whiskers")], [], 0, Now)));

        Assert.Equal(0, connection.QuerySingle<int>("SELECT COUNT(*) FROM items WHERE user_id = 7"));
        Assert.Single(store.Open(7, 1));

        return Task.CompletedTask;
    });

    private static void Migrate(MySqlConnection connection)
    {
        foreach (var name in new[] { "218_NewcomerGuide", "219_NewcomerGifts" }) {
            connection.Execute(File.ReadAllText(HabbiconPacketTests.Repo($"Database/Migrations/{name}.sql")));
        }
    }

    private static void AddPlayer(MySqlConnection connection) =>
        connection.Execute("INSERT INTO users (id, username) VALUES (7, 'Newbie'); INSERT INTO users_settings (user_id) VALUES (7)");
}
