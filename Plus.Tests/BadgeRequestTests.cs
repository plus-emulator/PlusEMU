using Dapper;
using Microsoft.Extensions.Time.Testing;
using Plus.Communication.Packets.Incoming.Badges;
using Plus.Communication.Packets.Outgoing;
using Plus.Communication.Packets.Outgoing.Badges;
using Plus.HabboHotel.Badges;
using Plus.HabboHotel.Badges.Rarity;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.Inventory;
using Xunit;

namespace Plus.Tests;

public sealed class BadgeRequestTests
{
    private static readonly DateTimeOffset Now = new(2042, 2, 3, 12, 0, 0, TimeSpan.Zero);

    [FoundationRuntimeDatabaseFact]
    public Task AnOpenRequestGivesItsBadgeOnce() => FoundationRuntimeDatabase.Run(async (database, connection) =>
    {
        connection.Execute(File.ReadAllText(HabbiconPacketTests.Repo("Database/Migrations/230_SmallFeatures.sql")));
        connection.Execute("""
            INSERT INTO users (id, username) VALUES (7, 'Alice');
            INSERT IGNORE INTO badge_definitions (code) VALUES ('TEST1'), ('TEST2');
            INSERT INTO badge_requests (request_code, badge_code, enabled, starts_at, ends_at) VALUES
            ('open', 'TEST1', 1, '2042-02-01', '2042-02-05'), ('over', 'TEST2', 1, NULL, '2042-02-03 12:00:00'),
            ('soon', 'TEST2', 1, '2042-02-04', NULL), ('closed', 'TEST2', 0, NULL, NULL);
            """);
        var badges = new BadgeManager(database, TestGameClientManager.Empty, TestLogging.For<BadgeManager>());
        await badges.Init();
        var habbo = new Habbo { Id = 7, Inventory = new InventoryComponent() };
        var (client, sent) = HabbiconTestSupport.Client(habbo);
        var service = new BadgeInformationService(badges, new BadgeRequestStore(database, badges), new FakeTimeProvider(Now));

        await new GetBadgeRequestStatusEvent(service).Parse(client, HabbiconTestSupport.Incoming("open"));
        Assert.Equal(0, sent[^1].Payload[^1]);

        await new RequestBadgeEvent(service).Parse(client, HabbiconTestSupport.Incoming("open"));
        Assert.Equal((ServerPacketHeader.BadgeRequestStatusComposer, 1), (sent[^1].Header, sent[^1].Payload[^1]));
        Assert.True(habbo.Inventory.Badges.HasBadge("TEST1"));

        connection.Execute("DELETE FROM user_badge_requests");
        service.ShowRequest(client, "open");
        Assert.Equal(1, sent[^1].Payload[^1]);
        service.Request(client, "open");
        Assert.Equal(1, connection.ExecuteScalar<int>("SELECT COUNT(*) FROM user_badges"));
        connection.Execute("INSERT INTO user_badge_requests (user_id, request_code, created_at) VALUES (7, 'open', '2042-02-03')");

        connection.Execute("DELETE FROM user_badges");
        service.Request(client, "open");

        foreach (var code in new[] { "over", "soon", "closed", "unknown" }) {
            service.Request(client, code);
            Assert.Equal(0, sent[^1].Payload[^1]);
        }

        Assert.Equal(0, connection.ExecuteScalar<int>("SELECT COUNT(*) FROM user_badges"));
        Assert.Equal("open", connection.QuerySingle<string>("SELECT request_code FROM user_badge_requests"));
    });

    [Fact]
    public async Task BadgeInfoHasTheOwnersAndTheRarity()
    {
        var packet = new HabbiconTestSupport.RecordingPacket();
        new BadgeInfoComposer("ACH_Test1", new(4, BadgeRarityTier.Mythical)).Compose(packet);
        Assert.Equal([0, "ACH_Test1", 4, 4], packet.Writes);

        var (client, sent) = HabbiconTestSupport.Client(new Habbo { Id = 7 });
        var service = new BadgeInformationService(null!, null!, TimeProvider.System);
        await new GetBadgeInfoEvent(service).Parse(client, HabbiconTestSupport.Incoming("ACH_Test1"));
        await new GetBadgeInfoEvent(service).Parse(client, HabbiconTestSupport.Incoming(""));
        Assert.Equal(ServerPacketHeader.BadgeInfoComposer, Assert.Single(sent).Header);
    }
}
