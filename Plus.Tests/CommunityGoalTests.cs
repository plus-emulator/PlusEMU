using Dapper;
using Microsoft.Extensions.Logging.Abstractions;
using MySqlConnector;
using Plus.Communication.Packets;
using Plus.Communication.Packets.Outgoing.LandingView;
using Plus.Database;
using Plus.HabboHotel.Badges;
using Plus.HabboHotel.Campaigns;
using Plus.HabboHotel.CommunityGoals;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Groups;
using Plus.HabboHotel.Quests;
using Plus.HabboHotel.RoomCompetitions;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.Authentication;
using Plus.Plugin;
using Xunit;

namespace Plus.Tests;

[Collection(CampaignFeatureCollection.Name)]
public sealed class CommunityGoalTests(CampaignFeatureTables tables)
{
    private static readonly DateTimeOffset Now = new(2040, 2, 3, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(0, 0, 10, 0)]
    [InlineData(5, 0, 5, 50)]
    [InlineData(10, 1, 10, 0)]
    [InlineData(15, 1, 5, 50)]
    [InlineData(20, 2, 20, 0)]
    [InlineData(40, 3, 0, 0)]
    [InlineData(90, 3, 0, 0)]
    public void ThePointsReachTheLevelsInOrder(int total, int level, int toNext, int percent) =>
        Assert.Equal(new CommunityGoalStanding(total, level, toNext, percent), Goal(CommunityGoalMode.Points).Measure(0, total));

    [Theory]
    [InlineData(0, 0, 0, 10, 0)]
    [InlineData(0, 5, 0, 5, 50)]
    [InlineData(5, 0, 0, -5, 50)]
    [InlineData(20, 5, -1, -5, 50)]
    [InlineData(5, 20, 1, 5, 50)]
    [InlineData(100, 0, -3, 0, 0)]
    public void TheMeterLeansToTheSideThatLeads(int one, int two, int level, int toNext, int percent) =>
        Assert.Equal(new CommunityGoalStanding(one + two, level, toNext, percent), Goal(CommunityGoalMode.Vote).Measure(one, two));

    [Theory]
    [InlineData(10, 10, 40)]
    [InlineData(0, 10, 40)]
    [InlineData(10, 50, 40)]
    public void AGoalNeedsThreeRisingLevels(int one, int two, int three) => Assert.False((Goal(CommunityGoalMode.Points) with { Levels = [one, two, three] }).IsValid);

    [Fact]
    public void TheProgressMessageHoldsEveryFieldInOrder()
    {
        var packet = Sent(new CommunityGoalProgressComposer(new("lympix", true, 3, 2, new(15, 1, 5, 50), 60, [1, 9])));

        Assert.Equal(2079u, packet.Header);
        Assert.Equal("01" + "00000003" + "00000002" + "0000000F" + "00000001" + "00000005" + "00000032" + "00066C796D706978" + "0000003C" + "00000002" + "00000001" + "00000009",
            Convert.ToHexString(packet.Payload));
    }

    [Fact]
    public void TheHallOfFameMessageHoldsEveryPlayer()
    {
        var packet = Sent(new CommunityGoalHallOfFameComposer("a", [new(7, "b", "c", 1, 5)]));

        Assert.Equal(1397u, packet.Header);
        Assert.Equal("000161" + "00000001" + "00000007" + "000162" + "000163" + "00000001" + "00000005", Convert.ToHexString(packet.Payload));
    }

    [FoundationRuntimeDatabaseFact]
    public void TheExamplesAreValidAndSwitchedOff() => Run((world, connection) =>
    {
        var goals = new CommunityGoalStore(world.Database).Load();

        Assert.Equal(["friendshipChallenge", "PALOOZAVOTE01"], goals.Where(goal => goal.CampaignId.Value != CampaignFeatureTables.LiveCampaign).Select(goal => goal.Code));
        Assert.All(goals, goal => Assert.True(goal.IsValid));
        Assert.Equal(0, connection.QuerySingle<int>("SELECT SUM(enabled) FROM campaigns WHERE code LIKE 'example%'"));
    });

    [FoundationRuntimeDatabaseFact]
    public void OnlyTheChosenActionScores() => Run((world, connection) =>
    {
        world.Goals.Count(world.Habbo(1), QuestType.SocialRespect, 0);
        world.Goals.Count(world.Habbo(1), QuestType.SocialRespect, 0);
        world.Goals.Count(world.Habbo(1), QuestType.SocialDance, 0);
        world.Goals.CountCompletedQuest(world.Habbo(1));

        Assert.Equal(4, connection.QuerySingle<int>("SELECT score FROM community_goal_scores WHERE user_id = 1"));
    });

    [FoundationRuntimeDatabaseFact]
    public void AGoalForOneFurniIgnoresOtherFurni() => Run((world, connection) =>
    {
        connection.Execute("UPDATE community_goals SET goal_data = 12 WHERE code = 'live'");
        world.Goals.Reload().Wait();

        world.Goals.Count(world.Habbo(1), QuestType.SocialRespect, 11);
        world.Goals.Count(world.Habbo(1), QuestType.SocialRespect, 12);

        Assert.Equal(2, connection.QuerySingle<int>("SELECT score FROM community_goal_scores WHERE user_id = 1"));
    });

    [FoundationRuntimeDatabaseFact]
    public void AnEndedGoalIsShownAsExpiredAndNoLongerScores() => Run((world, connection) =>
    {
        world.Goals.Count(world.Habbo(1), QuestType.SocialRespect, 0);
        world.End();
        world.Goals.Count(world.Habbo(1), QuestType.SocialRespect, 0);

        world.Goals.ShowProgress(world.Client(1));

        Assert.Equal(1, world.Sent(1).Single(packet => packet.Header == 2079).Payload[0]);
        Assert.Equal(2, connection.QuerySingle<int>("SELECT score FROM community_goal_scores WHERE user_id = 1"));
    });

    [FoundationRuntimeDatabaseFact]
    public void WithoutACampaignNothingIsSent() => Run((world, _) =>
    {
        world.TurnOff();

        world.Goals.ShowProgress(world.Client(1));
        world.Goals.ShowHallOfFame(world.Client(1), "live");

        Assert.Empty(world.Sent(1));
    });

    [FoundationRuntimeDatabaseFact]
    public void ThePlayerWhoScoredFirstRanksHigher() => Run((world, connection) =>
    {
        var store = new CommunityGoalStore(world.Database);
        store.AddScore(world.GoalId, 1, 0, 5, Now.AddMinutes(2));
        store.AddScore(world.GoalId, 2, 0, 5, Now.AddMinutes(1));
        store.AddScore(world.GoalId, 3, 0, 9, Now.AddMinutes(3));

        Assert.Equal([3, 2, 1], store.Top(world.GoalId, 10).Select(entry => entry.UserId));
        Assert.Equal([1, 2, 3], store.Top(world.GoalId, 10).Select(entry => entry.Rank));
        Assert.Equal(new OwnScore(5, 0, 3), store.FindScore(world.GoalId, 1));
        Assert.Equal(new OwnScore(0, 0, 0), store.FindScore(world.GoalId, 4));
        Assert.Equal((0L, 19L), store.Totals(world.GoalId));
    });

    [FoundationRuntimeDatabaseFact]
    public void APlayerVotesOneTime() => Run((world, connection) =>
    {
        world.MakeVote();

        world.Goals.Vote(world.Client(1), 3);
        world.Goals.Vote(world.Client(1), 1);
        world.Goals.Vote(world.Client(1), 2);
        world.Goals.Vote(world.Client(2), 2);

        Assert.Equal([(1, 1), (2, 2)], connection.Query<(int, int)>("SELECT user_id, side FROM community_goal_scores ORDER BY user_id"));
        Assert.Equal(2, world.Sent(1).Count(packet => packet.Header == 3096 && packet.Payload[0] == 1));
    });

    [FoundationRuntimeDatabaseFact]
    public void ThePrizesAreGivenOneTimeInTheOrderOfTheRanking() => Run((world, connection) =>
    {
        connection.Execute("INSERT INTO community_goal_prizes VALUES (@GoalId, 1, 1, 'AC1'), (@GoalId, 2, 2, 'AC2')", new { world.GoalId });
        connection.Execute("INSERT INTO community_goal_scores VALUES (@GoalId, 1, 0, 4, NOW()), (@GoalId, 2, 0, 9, NOW()), (@GoalId, 3, 0, 3, NOW()), (@GoalId, 4, 0, 1, NOW())", new { world.GoalId });
        world.End();
        world.Goals.Reload().Wait();

        world.Goals.CloseEnded();
        world.Goals.CloseEnded();

        Assert.Equal([(1, "AC2"), (2, "AC1"), (3, "AC2")], connection.Query<(int, string)>("SELECT user_id, badge_id FROM user_badges ORDER BY user_id"));
    });

    [FoundationRuntimeDatabaseFact]
    public void OnlyTheWinningSideGetsPrizes() => Run((world, connection) =>
    {
        world.MakeVote();
        connection.Execute("INSERT INTO community_goal_prizes VALUES (@GoalId, 1, 100, 'AC1')", new { world.GoalId });
        world.Goals.Vote(world.Client(1), 1);
        world.Goals.Vote(world.Client(2), 2);
        world.Goals.Vote(world.Client(3), 2);
        world.End();
        world.Goals.Reload().Wait();

        world.Goals.CloseEnded();

        Assert.Equal([2, 3], connection.Query<int>("SELECT user_id FROM user_badges ORDER BY user_id"));
    });

    [FoundationRuntimeDatabaseFact]
    public void TheOnlineGoalStaysReachedAndGivesItsBadgeOneTime() => Run((world, connection) =>
    {
        connection.Execute("INSERT INTO online_goals (campaign_id, users_needed, badge) VALUES (9001, 3, 'AC1')");
        world.Online.Reload().Wait();

        world.PlayersOnline = 2;
        world.Online.Claim(world.Client(1));
        world.Online.Show(world.Client(1));
        world.PlayersOnline = 3;
        world.Online.Show(world.Client(1));
        world.PlayersOnline = 1;
        world.Online.Claim(world.Client(1));
        world.Online.Claim(world.Client(1));

        Assert.Equal([1, 2, 3, 3], world.Sent(1).Where(packet => packet.Header == 1804).Select(packet => (int)packet.Payload[3]));
        Assert.Equal(1, connection.QuerySingle<int>("SELECT COUNT(*) FROM user_badges WHERE user_id = 1 AND badge_id = 'AC1'"));
    });

    private static CommunityGoal Goal(CommunityGoalMode mode) => new(1, "goal", new CampaignId(1), mode, null, 0, 1, [10, 20, 40], 0, 0, []);

    private static (uint Header, byte[] Payload) Sent(IServerPacket packet)
    {
        var (client, sent) = HabbiconTestSupport.Client(new Habbo { Id = 1, Username = "One" });
        client.Send(packet);

        return Assert.Single(sent);
    }

    private void Run(Action<World, MySqlConnection> test)
    {
        var connection = tables.Reset(4);
        connection.Execute("INSERT INTO community_goals (code, campaign_id, goal_type, points, level_one, level_two, level_three) VALUES ('live', 9001, 11, 2, 10, 20, 40)");
        test(new World(tables.Database, connection), connection);
    }

    private sealed class World
    {
        private readonly Dictionary<int, (GameClient Client, List<(uint Header, byte[] Payload)> Sent)> _players = [];
        private readonly FixedCampaigns _campaigns = new();
        private readonly MySqlConnection _connection;

        public IDatabase Database { get; }
        public int GoalId { get; }
        public int PlayersOnline { get; set; }
        public CommunityGoals Goals { get; }
        public OnlineGoals Online { get; }

        public World(IDatabase database, MySqlConnection connection)
        {
            Database = database;
            _connection = connection;
            GoalId = connection.QuerySingle<int>("SELECT id FROM community_goals WHERE code = 'live'");
            Schedule(true, null);
            var clients = CatalogSnapshotTestSupport.Proxy<IGameClientManager>((method, _) => method == "get_Count" ? PlayersOnline : null);
            var badges = new BadgeManager(database, clients, NullLogger<BadgeManager>.Instance);
            badges.Init().Wait();
            Goals = new(new CommunityGoalStore(database), new RoomCompetitionStore(database), _campaigns, badges,
                CatalogSnapshotTestSupport.Proxy<IGroupManager>((_, _) => null), clients, new FixedTimeProvider(Now), NullLogger<CommunityGoals>.Instance);
            Online = new(new OnlineGoalStore(database, badges), _campaigns, badges, clients, new AccountSessionGate(), new FixedTimeProvider(Now));
            Goals.Reload().Wait();
        }

        public GameClient Client(int id)
        {
            if (!_players.TryGetValue(id, out var player)) {
                var habbo = new Habbo { Id = id, Username = "Player" + id, Access = Plus.HabboHotel.Permissions.UserAccess.Empty };
                habbo.Inventory = new();
                _players[id] = player = HabbiconTestSupport.Client(habbo);
            }

            return player.Client;
        }

        public Habbo Habbo(int id) => Client(id).GetHabbo();

        public List<(uint Header, byte[] Payload)> Sent(int id)
        {
            Client(id);

            return _players[id].Sent;
        }

        public void End() => Schedule(true, Now.AddMinutes(-1));

        public void TurnOff() => Schedule(false, null);

        public void MakeVote()
        {
            _connection.Execute("UPDATE community_goals SET mode = 'vote', goal_type = NULL WHERE code = 'live'");
            Goals.Reload().Wait();
        }

        private void Schedule(bool enabled, DateTimeOffset? endsAt)
        {
            CampaignCode.TryParse("live", out var code);
            _campaigns.Book = new([new Campaign(new CampaignId(CampaignFeatureTables.LiveCampaign), code, "Live", Campaign.HotelOwner,
                new CampaignWindow(enabled, null, endsAt), CampaignPromo.None, CampaignContent.None, 1, null, Now)]);
        }
    }
}
