using Dapper;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Plus.Communication.Packets;
using Plus.HabboHotel.Badges;
using Plus.HabboHotel.Campaigns;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.TreasureHunts;
using Plus.HabboHotel.Users;
using Plus.Plugin;
using Xunit;

namespace Plus.Tests;

[Collection(CampaignFeatureCollection.Name)]
public sealed class TreasureHuntTests(CampaignFeatureTables tables)
{
    private const uint Update = 1383;
    private const uint Fail = 1843;
    private static readonly DateTimeOffset Now = new(2040, 2, 3, 12, 0, 0, TimeSpan.Zero);

    [FoundationRuntimeDatabaseFact]
    public void EachStepCountsOneTimeAndTheLastOneGivesTheBadge()
    {
        var world = new World(tables);

        world.Find(1, "one");
        world.Find(1, "one");
        world.Find(1, "wrong");
        world.Find(1, "two");

        Assert.Equal(["0004" + "68756E74" + "00000001" + "00000002" + "00", "0004" + "68756E74" + "00000002" + "00000002" + "01"],
            world.Sent(1).Where(packet => packet.Header == Update).Select(packet => Convert.ToHexString(packet.Payload)));
        Assert.Equal(1, world.Badges());
    }

    [FoundationRuntimeDatabaseFact]
    public void TheHotelHearsOfTheFirstWinnerOnly()
    {
        var world = new World(tables);

        foreach (var player in new[] { 1, 2 }) {
            world.Find(player, "one");
            world.Find(player, "two");
        }

        Assert.Equal(1, world.Announcements);
        Assert.Equal(2, world.Badges());
    }

    [FoundationRuntimeDatabaseFact]
    public void ALowLevelPlayerHearsTheLevelTheyNeed()
    {
        var world = new World(tables, minLevel: 50);

        world.Find(1, "one");

        Assert.Equal("0004" + "68756E74" + "00000032" + "00000000", Convert.ToHexString(world.Sent(1).Single(packet => packet.Header == Fail).Payload));
    }

    [FoundationRuntimeDatabaseFact]
    public void AHuntOfAnOffCampaignIsSilent()
    {
        var world = new World(tables, enabled: false);

        world.Find(1, "one");

        Assert.Empty(world.Sent(1));
    }

    private sealed class World
    {
        private readonly CampaignFeatureTables _tables;
        private readonly FakeTimeProvider _clock = new(Now);
        private readonly TreasureHunts _hunts;
        private readonly Dictionary<int, (GameClient Client, List<(uint Header, byte[] Payload)> Sent)> _players = [];

        public int Announcements { get; private set; }

        public World(CampaignFeatureTables tables, int minLevel = 0, bool enabled = true)
        {
            _tables = tables;
            var connection = tables.Reset(2);
            connection.Execute("INSERT INTO treasure_hunts (id, code, campaign_id, min_level, badge) VALUES (901, 'hunt', 9001, @minLevel, 'AC1'); " +
                "INSERT INTO treasure_hunt_steps VALUES (901, 'one'), (901, 'two')", new { minLevel });
            CampaignCode.TryParse("live", out var code);
            var campaigns = new FixedCampaigns(new Campaign(new CampaignId(CampaignFeatureTables.LiveCampaign), code, "Live", Campaign.HotelOwner,
                new CampaignWindow(enabled, null, null), CampaignPromo.None, CampaignContent.None, 1, null, Now));
            var clients = CatalogSnapshotTestSupport.Proxy<IGameClientManager>((method, _) =>
            {
                if (method == nameof(IGameClientManager.SendPacket)) {
                    Announcements++;
                }

                return null;
            });
            var badges = new BadgeManager(tables.Database, clients, NullLogger<BadgeManager>.Instance);
            badges.Init().Wait();
            _hunts = new(new TreasureHuntStore(tables.Database, badges), campaigns, badges, clients, _clock);
        }

        public void Find(int player, string step)
        {
            _clock.Advance(TimeSpan.FromSeconds(1));
            _hunts.FindStep(Player(player).Client, "hunt", step);
        }

        public List<(uint Header, byte[] Payload)> Sent(int player) => Player(player).Sent;

        public int Badges() => _tables.Connection.QuerySingle<int>("SELECT COUNT(*) FROM user_badges WHERE badge_id = 'AC1'");

        private (GameClient Client, List<(uint Header, byte[] Payload)> Sent) Player(int id)
        {
            if (!_players.TryGetValue(id, out var player)) {
                _players[id] = player = HabbiconTestSupport.Client(new Habbo { Id = id, Username = "Player" + id, Access = UserAccess.Empty, Inventory = new() });
            }

            return player;
        }
    }
}
