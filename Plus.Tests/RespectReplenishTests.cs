using Dapper;
using Microsoft.Extensions.Time.Testing;
using Plus.Communication.Packets.Incoming.Users;
using Plus.Communication.Packets.Outgoing;
using Plus.Database;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.Respect;
using Xunit;

namespace Plus.Tests;

public sealed class RespectReplenishTests
{
    private static readonly DateTimeOffset Now = new(2042, 2, 3, 12, 0, 0, TimeSpan.Zero);

    [FoundationRuntimeDatabaseFact]
    public Task APlayerWithoutRespectsBuysThemOncePerDay() => Run(async world =>
    {
        Assert.Equal(1, world.Service.ReplenishesLeft(7));
        await world.Ask();
        Assert.Equal((10, 0, 30), (world.Stats.DailyRespectPoints, world.Stats.RespectReplenishesLeft, world.Habbo.Duckets));
        Assert.Equal(30, world.StoredDuckets);
        Assert.Equal([ServerPacketHeader.UserObjectComposer, ServerPacketHeader.HabboActivityPointNotificationComposer], world.Sent.Select(packet => packet.Header));
        Assert.Equal(0, world.Service.ReplenishesLeft(7));

        // A second session that still thinks it may buy is stopped by the database.
        world.Stats.DailyRespectPoints = 0;
        world.Stats.RespectReplenishesLeft = 1;
        await world.Ask();
        Assert.Equal((0, 30), (world.Stats.DailyRespectPoints, world.StoredDuckets));

        world.Clock.Advance(TimeSpan.FromDays(1));
        Assert.Equal(1, world.Service.ReplenishesLeft(7));
        await world.Ask();
        Assert.Equal((10, 10), (world.Stats.DailyRespectPoints, world.StoredDuckets));
    });

    [FoundationRuntimeDatabaseFact]
    public Task NothingIsSoldWithRespectsLeftWithoutDucketsOrWhenSwitchedOff() => Run(async world =>
    {
        world.Stats.DailyRespectPoints = 1;
        await world.Ask();
        world.Stats.DailyRespectPoints = 0;
        world.Settings.Values["respect.replenish.cost"] = "51";
        await world.Ask();
        world.Settings.Values["respect.replenish.cost"] = "20";
        world.Settings.Values["respect.replenish.enabled"] = "0";
        await world.Ask();
        Assert.Equal(0, world.Service.ReplenishesLeft(7));
        Assert.Equal((0, 50), (world.Stats.DailyRespectPoints, world.StoredDuckets));
        Assert.Empty(world.Sent);
    });

    private static Task Run(Func<World, Task> test) => FoundationRuntimeDatabase.Run((database, connection) =>
    {
        connection.Execute("INSERT INTO users (id, username) VALUES (7, 'Alice'); INSERT INTO user_statistics (id) VALUES (7); INSERT INTO user_currencies (user_id, type, amount) VALUES (7, 0, 50)");
        connection.Execute(File.ReadAllText(HabbiconPacketTests.Repo("Database/Migrations/230_SmallFeatures.sql")));

        return test(new World(database, connection));
    });

    private sealed class World
    {
        private readonly System.Data.IDbConnection _connection;
        private readonly GameClient _client;

        public World(IDatabase database, System.Data.IDbConnection connection)
        {
            _connection = connection;
            Habbo.Duckets = 50;
            (_client, Sent) = HabbiconTestSupport.Client(Habbo);
            Service = new(new RespectReplenishStore(database), Settings, new TestRewardProgress(), Clock);
            Clock.SetLocalTimeZone(TimeZoneInfo.Utc);
        }

        public FakeTimeProvider Clock { get; } = new(Now);
        public TestRoomSettings Settings { get; } = new([]);
        public Habbo Habbo { get; } = new() { Id = 7, Username = "Alice", HabboStats = new(0, 0, 0, 0, 0, 0, 0, 0, 0, "") { RespectReplenishesLeft = 1 } };
        public HabboStats Stats => Habbo.HabboStats!;
        public List<(uint Header, byte[] Payload)> Sent { get; }
        public RespectReplenishService Service { get; }
        public int StoredDuckets => _connection.ExecuteScalar<int>("SELECT amount FROM user_currencies WHERE user_id = 7 AND type = 0");

        public Task Ask()
        {
            if (Service.ReplenishesLeft(7) > 0) {
                Stats.RespectReplenishesLeft = 1;
            }

            return new ReplenishRespectEvent(Service).Parse(_client, HabbiconTestSupport.Incoming());
        }
    }
}
