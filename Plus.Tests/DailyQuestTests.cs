using System.Buffers.Binary;
using Dapper;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using MySqlConnector;
using Plus.Core.Settings;
using Plus.HabboHotel.Campaigns;
using Plus.HabboHotel.Catalog;
using Plus.HabboHotel.Friends;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Quests;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.Messenger;
using Plus.Plugin;
using Xunit;

namespace Plus.Tests;

[Collection(CampaignFeatureCollection.Name)]
public sealed class DailyQuestTests(CampaignFeatureTables tables)
{
    private const uint DailyQuest = 696;
    private const uint QuestList = 1571;
    private const uint SeasonalQuestList = 2519;
    private const uint DailyOffer = 2901;
    private static readonly DateTimeOffset Now = new(2040, 2, 3, 12, 0, 0, TimeSpan.Zero);

    [FoundationRuntimeDatabaseFact]
    public void TheHotelOffersTheChosenNumberOfEasyAndHardQuests() => Run((world, _) =>
    {
        world.Choices = "2";

        var (first, easy, hard) = world.Ask(true, 0);

        Assert.Equal((2, 2), (easy, hard));
        Assert.NotEqual(first, world.Ask(true, 1).Id);
        Assert.Equal(first, world.Ask(true, 2).Id);
        Assert.NotEqual(first, world.Ask(false, 0).Id);
    });

    [FoundationRuntimeDatabaseFact]
    public void ANewHotelHasNoDailyQuests() => Run((world, connection) =>
    {
        world.Choices = connection.QuerySingle<string>("SELECT value FROM server_settings WHERE `key` = 'quests.daily_choices'");

        Assert.Equal((0, 0, 0), world.Ask(true, 0));

        world.Choices = null;

        Assert.Equal((0, 0, 0), world.Ask(true, 0));
    });

    [FoundationRuntimeDatabaseFact]
    public void ADoneQuestComesBackOnAnotherDayAndPaysAgain() => Run((world, connection) =>
    {
        world.Choices = "10";
        var dance = world.Quest("DANCE");

        world.Daily.Activate(world.Client, dance);
        Assert.Equal(dance, world.Ask(false, 0).Id);
        world.Quests.ProgressUserQuest(world.Client, QuestType.SocialDance);
        world.Daily.Activate(world.Client, dance);
        world.Quests.ProgressUserQuest(world.Client, QuestType.SocialDance);

        Assert.Equal(20, connection.QuerySingle<int>("SELECT amount FROM user_currencies WHERE user_id = 1 AND type = 0"));
        Assert.Equal(3, world.Ask(true, 0).Easy);

        world.Clock.Advance(TimeSpan.FromDays(1));
        Assert.Equal(4, world.Ask(true, 0).Easy);
        world.Daily.Activate(world.Client, dance);
        world.Quests.ProgressUserQuest(world.Client, QuestType.SocialDance);

        Assert.Equal(40, connection.QuerySingle<int>("SELECT amount FROM user_currencies WHERE user_id = 1 AND type = 0"));
    });

    [FoundationRuntimeDatabaseFact]
    public void ACancelledQuestIsOfferedAgain() => Run((world, _) =>
    {
        world.Choices = "10";
        world.Daily.Activate(world.Client, world.Quest("DANCE"));

        world.Daily.Cancel(world.Client);

        Assert.Equal(0, world.Client.GetHabbo().HabboStats!.QuestId);
        Assert.Equal(4, world.Ask(true, 0).Easy);
    });

    [FoundationRuntimeDatabaseFact]
    public void OnlyTheHotelViewStartsDailyQuests() => Run((world, _) =>
    {
        world.Progress.Start(world.Client, world.Quest("DANCE"));
        Assert.Equal(0, world.Client.GetHabbo().HabboStats!.QuestId);

        world.Choices = "0";
        world.Daily.Activate(world.Client, world.Quest("DANCE"));
        Assert.Equal(0, world.Client.GetHabbo().HabboStats!.QuestId);

        world.Quests.GetList(world.Client, null);
        Assert.DoesNotContain("daily", System.Text.Encoding.UTF8.GetString(world.Last(QuestList)));
    });

    [FoundationRuntimeDatabaseFact]
    public void TheCalendarGetsOpenQuestsAndDoneQuestsWithoutAnId() => Run((world, connection) =>
    {
        world.AddSeason(connection);
        world.Client.GetHabbo().Quests[9101] = 1;

        world.Seasonal.ShowQuests(world.Client);

        var payload = world.Last(SeasonalQuestList);
        Assert.Equal(2, BinaryPrimitives.ReadInt32BigEndian(payload));
        Assert.Equal([0, 9102], Ids(payload, "season_1", "season_2"));
    });

    [FoundationRuntimeDatabaseFact]
    public void ACampaignStartsItsNextOpenQuest() => Run((world, connection) =>
    {
        world.AddSeason(connection);

        world.Seasonal.StartCampaign(world.Client, "season_3");
        Assert.Equal(0, world.Client.GetHabbo().HabboStats!.QuestId);
        world.Client.GetHabbo().Quests[9101] = 0;
        world.Seasonal.StartCampaign(world.Client, "season_2");
        Assert.Equal(0, world.Client.GetHabbo().HabboStats!.QuestId);
        world.Client.GetHabbo().Quests.Clear();
        world.Seasonal.StartCampaign(world.Client, "season_2");
        world.Seasonal.StartCampaign(world.Client, "season_1");

        Assert.Equal(9102, world.Client.GetHabbo().HabboStats!.QuestId);
    });

    [FoundationRuntimeDatabaseFact]
    public void TheOfferBelongsToTheDayOfTheCampaign() => Run((world, connection) =>
    {
        world.AddSeason(connection);
        connection.Execute("INSERT INTO campaign_daily_offers VALUES (9001, 1, 11), (9001, 2, 12)");

        world.Seasonal.ShowDailyOffer(world.Client);
        Assert.Equal(12, world.AskedOffer);

        world.Clock.Advance(TimeSpan.FromDays(1));
        world.AskedOffer = 0;
        world.Seasonal.ShowDailyOffer(world.Client);
        Assert.Equal(0, world.AskedOffer);
    });

    private static IEnumerable<int> Ids(byte[] payload, params string[] categories) => categories.Select(category =>
        BinaryPrimitives.ReadInt32BigEndian(payload.AsSpan(payload.AsSpan().IndexOf(System.Text.Encoding.UTF8.GetBytes(category)) + category.Length + 12)));

    private void Run(Action<World, MySqlConnection> test)
    {
        var connection = tables.Reset(1);
        connection.Execute("DELETE FROM quests WHERE id BETWEEN 9100 AND 9199; INSERT INTO user_statistics (id) VALUES (1)");
        test(new World(tables, connection), connection);
    }

    private sealed class World
    {
        private readonly List<(uint Header, byte[] Payload)> _sent;
        private readonly FixedCampaigns _campaigns = new();
        private readonly MySqlConnection _connection;

        public FakeTimeProvider Clock { get; } = new(Now);
        public string? Choices { get; set; } = "3";
        public int AskedOffer { get; set; }
        public GameClient Client { get; }
        public QuestManager Quests { get; }
        public QuestProgressService Progress { get; }
        public DailyQuests Daily { get; }
        public SeasonalQuests Seasonal { get; }

        public World(CampaignFeatureTables tables, MySqlConnection connection)
        {
            _connection = connection;
            (Client, _sent) = HabbiconTestSupport.Client(new Habbo
            {
                Id = 1,
                Username = "Player1",
                Access = UserAccess.Empty,
                HabboStats = new HabboStats(0, 0, 0, 0, 0, 0, 0, 0, 0, ""),
            });
            var store = new QuestProgressStore(tables.Database);
            Quests = new(tables.Database, CatalogSnapshotTestSupport.Proxy<IMessengerDataLoader>((_, _) => null), NullLogger<QuestManager>.Instance, store, _campaigns, Clock,
                DailyTaskTests.ClientList.Create([]));
            Quests.Reload().Wait();
            Progress = new(store, Quests);
            var settings = CatalogSnapshotTestSupport.Proxy<ISettingsManager>((_, arguments) => (string)arguments[0]! == "quests.daily_choices" ? Choices : null);
            Daily = new(new DailyQuestStore(tables.Database), Quests, Progress, settings, Clock);
            var catalog = CatalogSnapshotTestSupport.Proxy<ICatalogManager>((_, arguments) =>
            {
                AskedOffer = (int)arguments[0]!;

                return false;
            });
            Seasonal = new(Quests, Progress, _campaigns, new CampaignOfferStore(tables.Database), catalog,
                CatalogSnapshotTestSupport.Proxy<ICatalogSnapshotService>((_, _) => null), Clock);
        }

        public int Quest(string action) => _connection.QuerySingle<int>("SELECT id FROM quests WHERE type = 'daily' AND action = @action", new { action });

        public byte[] Last(uint header) => _sent.Last(packet => packet.Header == header).Payload;

        public (int Id, int Easy, int Hard) Ask(bool isEasy, int index)
        {
            Clock.Advance(TimeSpan.FromSeconds(1));
            Daily.Show(Client, isEasy, index);
            var payload = Last(DailyQuest);

            return payload[0] == 0 ? default
                : (Ids(payload, "daily").Single(), BinaryPrimitives.ReadInt32BigEndian(payload.AsSpan(^8)), BinaryPrimitives.ReadInt32BigEndian(payload.AsSpan(^4)));
        }

        public void AddSeason(MySqlConnection connection)
        {
            CampaignCode.TryParse("live", out var code);
            _campaigns.Book = new([new Campaign(new CampaignId(CampaignFeatureTables.LiveCampaign), code, "Live", Campaign.HotelOwner,
                new CampaignWindow(true, Now.AddHours(-30), null), CampaignPromo.None, CampaignContent.Quests, 1, null, Now)]);
            connection.Execute("INSERT INTO quests (id, campaign_id, type, level_num, goal_type, goal_data, action, sort_order, opens_after_seconds, closes_after_seconds) VALUES " +
                "(9101, 9001, 'season_1', 1, 12, 1, 'a', 1, NULL, 86400), (9102, 9001, 'season_2', 1, 12, 1, 'b', 2, 86400, 172800), " +
                "(9103, 9001, 'season_3', 1, 12, 1, 'c', 3, 172800, 259200)");
            Quests.Reload().Wait();
        }
    }
}
