using System.Data;
using Dapper;
using MySqlConnector;
using Plus.Communication.Flash;
using Plus.Communication.Packets.Outgoing;
using Plus.Database;
using Plus.HabboHotel.Campaigns;
using Plus.HabboHotel.Friends;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Quests;
using Plus.HabboHotel.Users;
using Plus.Plugin;
using Xunit;

namespace Plus.Tests;

public sealed class QuestProgressStoreDatabaseTests
{
    private const int UserId = 7;
    private static readonly Quest RequestFriend = new(115, "social", 3, QuestType.SocialFriend, 1, "REQUESTFRIEND", 10, "", 0, null);
    private static readonly Quest MoveItem = new(101, "room_builder", 1, QuestType.FurniMove, 3, "MOVEITEM", 10, "", 0, null);

    [RoomComponentDatabaseFact]
    public void StartRefusesACompletedQuestAndKeepsItsSavedRow() => WithSchema((database, connection) =>
    {
        connection.Execute("INSERT INTO user_quests (user_id, quest_id, progress) VALUES (@UserId, 115, 1)", new { UserId });

        var started = new QuestProgressStore(database).TryStart(UserId, RequestFriend, out var progress);

        Assert.False(started);
        Assert.Equal(1, progress);
        Assert.Equal(1, SavedProgress(connection, RequestFriend.Id));
        Assert.Equal(0, ActiveQuest(connection));
    });

    [RoomComponentDatabaseFact]
    public void StartKeepsTheSavedProgressOfAQuestInProgress() => WithSchema((database, connection) =>
    {
        connection.Execute("INSERT INTO user_quests (user_id, quest_id, progress) VALUES (@UserId, 101, 2)", new { UserId });

        var started = new QuestProgressStore(database).TryStart(UserId, MoveItem, out var progress);

        Assert.True(started);
        Assert.Equal(2, progress);
        Assert.Equal(2, SavedProgress(connection, MoveItem.Id));
        Assert.Equal(MoveItem.Id, ActiveQuest(connection));
    });

    [RoomComponentDatabaseFact]
    public void StartCreatesAnEmptyRowForANewQuest() => WithSchema((database, connection) =>
    {
        var started = new QuestProgressStore(database).TryStart(UserId, MoveItem, out var progress);

        Assert.True(started);
        Assert.Equal(0, progress);
        Assert.Equal(0, SavedProgress(connection, MoveItem.Id));
        Assert.Equal(MoveItem.Id, ActiveQuest(connection));
    });

    [RoomComponentDatabaseFact]
    public void ParallelStartsOfTheSameSavedQuestAllSucceed() => WithSchema((database, connection) =>
    {
        connection.Execute("INSERT INTO user_quests (user_id, quest_id, progress) VALUES (@UserId, 101, 2)", new { UserId });
        var store = new QuestProgressStore(database);

        for (var round = 0; round < 20; round++) {
            var starts = Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() => store.TryStart(UserId, MoveItem, out var progress) && progress == 2)));

            Assert.All(starts.GetAwaiter().GetResult(), Assert.True);
        }

        Assert.Equal(2, SavedProgress(connection, MoveItem.Id));
        Assert.Equal(MoveItem.Id, ActiveQuest(connection));
    });

    [RoomComponentDatabaseFact]
    public void ParallelStartsOfANewQuestAllSucceed() => WithSchema((database, connection) =>
    {
        var store = new QuestProgressStore(database);

        for (var round = 0; round < 20; round++) {
            connection.Execute("DELETE FROM user_quests");
            var starts = Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() => store.TryStart(UserId, MoveItem, out var progress) && progress == 0)));

            Assert.All(starts.GetAwaiter().GetResult(), Assert.True);
            Assert.Equal(0, SavedProgress(connection, MoveItem.Id));
        }
    });

    [RoomComponentDatabaseFact]
    public void QuestRewardWriteFailureLeavesTheQuestOpen() => WithSchema((database, connection) =>
    {
        connection.Execute("""
            INSERT INTO quests (id, type, level_num, goal_type, goal_data, action, pixel_reward, data_bit, reward_type)
                VALUES (115, 'social', 3, 10, 1, 'REQUESTFRIEND', 10, '', 0);
            CREATE TRIGGER reject_currency BEFORE INSERT ON user_currencies FOR EACH ROW
                SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'currency unavailable';
            """);
        var (manager, service) = Quests(database);
        var (client, sent) = Login();
        service.Start(client, RequestFriend.Id);
        sent.Clear();

        Assert.Throws<MySqlException>(() => manager.ProgressUserQuest(client, QuestType.SocialFriend));

        Assert.Equal(0, SavedProgress(connection, RequestFriend.Id));
        Assert.Equal(RequestFriend.Id, ActiveQuest(connection));
        Assert.Equal(0, UserCurrencyStore.Get(connection, UserId, 0));
        Assert.Equal(RequestFriend.Id, client.GetHabbo().HabboStats!.QuestId);
        Assert.Equal(0, client.GetHabbo().GetQuestProgress(RequestFriend.Id));
        Assert.Equal(0, client.GetHabbo().Duckets);
        Assert.Empty(sent);
    });

    [RoomComponentDatabaseFact]
    public void RewardTypeMinusOneCompletesTheQuestWithoutPayingCurrency() => WithSchema((database, connection) =>
    {
        connection.Execute("""
            INSERT INTO quests (id, type, level_num, goal_type, goal_data, action, pixel_reward, data_bit, reward_type)
                VALUES (115, 'social', 3, 10, 1, 'REQUESTFRIEND', 10, '', -1)
            """);
        var (manager, service) = Quests(database);
        var (client, sent) = Login();
        service.Start(client, RequestFriend.Id);
        sent.Clear();

        manager.ProgressUserQuest(client, QuestType.SocialFriend);

        Assert.Equal(1, SavedProgress(connection, RequestFriend.Id));
        Assert.Equal(0, ActiveQuest(connection));
        Assert.Equal(0, connection.ExecuteScalar<int>("SELECT credits FROM users WHERE id=7"));
        Assert.Empty(UserCurrencyStore.Load(connection, UserId));
        Assert.Equal(0, client.GetHabbo().Credits);
        Assert.Empty(client.GetHabbo().Currencies.Snapshot());
        Assert.Equal([ServerPacketHeader.QuestCompletedComposer, ServerPacketHeader.QuestListComposer], sent.Select(packet => packet.Header));
    });

    [RoomComponentDatabaseFact]
    public void CompletedQuestPaysItsRewardOnlyOnceInTheSameSessionAndAfterARelog() => WithSchema((database, connection) =>
    {
        connection.Execute("""
            INSERT INTO quests (id, type, level_num, goal_type, goal_data, action, pixel_reward, data_bit, reward_type) VALUES (115, 'social', 3, 10, 1, 'REQUESTFRIEND', 10, '', 0)
            """);
        var store = new QuestProgressStore(database);
        var manager = new QuestManager(database, CatalogSnapshotTestSupport.Proxy<IMessengerDataLoader>((_, _) => null),
            TestLogging.For<QuestManager>(), store, new FixedCampaigns(), TimeProvider.System, DailyTaskTests.ClientList.Create([]));
        manager.Init();
        var service = new QuestProgressService(store, manager);

        var (first, packets) = Login();
        service.Start(first, RequestFriend.Id);
        packets.Clear();
        manager.ProgressUserQuest(first, QuestType.SocialFriend);
        Assert.Equal(10, first.GetHabbo().Duckets);
        Assert.Equal(10, UserCurrencyStore.Get(connection, UserId, 0));
        Assert.Equal(new[] { ServerPacketHeader.QuestCompletedComposer, ServerPacketHeader.QuestListComposer,
            ServerPacketHeader.HabboActivityPointNotificationComposer }, packets.Select(packet => packet.Header));
        var reward = new FlashIncomingPacket { Buffer = packets[^1].Payload };
        Assert.Equal((10, 10, 0), (reward.ReadInt(), reward.ReadInt(), reward.ReadInt()));

        service.Start(first, RequestFriend.Id);
        manager.ProgressUserQuest(first, QuestType.SocialFriend);
        Assert.Equal(10, first.GetHabbo().Duckets);

        var (relogged, sent) = Login();
        service.Start(relogged, RequestFriend.Id);
        manager.ProgressUserQuest(relogged, QuestType.SocialFriend);

        Assert.Equal(0, relogged.GetHabbo().Duckets);
        Assert.Equal(10, UserCurrencyStore.Get(connection, UserId, 0));
        Assert.Equal(0, relogged.GetHabbo().HabboStats!.QuestId);
        Assert.DoesNotContain(sent, packet => packet.Header == ServerPacketHeader.QuestStartedComposer);
        Assert.Equal(1, SavedProgress(connection, RequestFriend.Id));
        Assert.Equal(0, ActiveQuest(connection));
    });

    [RoomComponentDatabaseFact]
    public void LoginLoadsSavedQuestProgressSoTheListAndTheNextStepContinueFromIt() => WithSchema((database, connection) =>
    {
        connection.Execute("""
            INSERT INTO quests (id, type, level_num, goal_type, goal_data, action, pixel_reward, data_bit, reward_type) VALUES (115, 'social', 1, 10, 1, 'REQUESTFRIEND', 10, '', 0),
                (116, 'social', 2, 9, 3, 'CHAT', 10, '', 0),
                (101, 'room_builder', 1, 0, 5, 'MOVEITEM', 10, '', 0);
            INSERT INTO user_quests (user_id, quest_id, progress) VALUES (7, 115, 1), (7, 101, 2);
            UPDATE user_statistics SET quest_id = 101 WHERE id = 7;
            """);
        var store = new QuestProgressStore(database);
        var manager = new QuestManager(database, CatalogSnapshotTestSupport.Proxy<IMessengerDataLoader>((_, _) => null),
            TestLogging.For<QuestManager>(), store, new FixedCampaigns(), TimeProvider.System, DailyTaskTests.ClientList.Create([]));
        manager.Init();
        var (client, sent) = Login(activeQuest: 101);

        new LoadUserQuestsTask(database).Load(client.GetHabbo()).GetAwaiter().GetResult();
        manager.GetList(client, null);

        var list = ListedQuests(sent.Last(packet => packet.Header == ServerPacketHeader.QuestListComposer).Payload);
        Assert.Equal((116, false, 0), list["social"]);
        Assert.Equal((101, true, 2), list["room_builder"]);

        manager.ProgressUserQuest(client, QuestType.FurniMove);

        Assert.Equal(3, SavedProgress(connection, 101));
        Assert.Equal(0, client.GetHabbo().Duckets);
    });

    [RoomComponentDatabaseFact]
    public void ProgressOnACompletedActiveQuestPaysNothingAndKeepsTheSavedRow() => WithSchema((database, connection) =>
    {
        connection.Execute("""
            INSERT INTO quests (id, type, level_num, goal_type, goal_data, action, pixel_reward, data_bit, reward_type) VALUES (101, 'room_builder', 1, 0, 3, 'MOVEITEM', 10, '', 0);
            INSERT INTO user_quests (user_id, quest_id, progress) VALUES (7, 101, 3);
            """);
        var (manager, _) = Quests(database);
        var (client, sent) = Login(activeQuest: MoveItem.Id);
        client.GetHabbo().Quests[MoveItem.Id] = 2;

        manager.ProgressUserQuest(client, QuestType.FurniMove);

        client.GetHabbo().HabboStats!.QuestId = MoveItem.Id;
        client.GetHabbo().Quests[MoveItem.Id] = 0;
        manager.ProgressUserQuest(client, QuestType.FurniMove);

        Assert.Equal(0, client.GetHabbo().Duckets);
        Assert.DoesNotContain(sent, packet => packet.Header == ServerPacketHeader.QuestCompletedComposer);
        Assert.Equal(3, SavedProgress(connection, MoveItem.Id));
    });

    [RoomComponentDatabaseFact]
    public void CompletingOrCancellingAQuestKeepsAnotherActiveQuest() => WithSchema((database, connection) =>
    {
        connection.Execute("INSERT INTO user_quests (user_id, quest_id, progress) VALUES (7, 115, 0); UPDATE user_statistics SET quest_id = 101 WHERE id = 7");
        var store = new QuestProgressStore(database);

        Assert.True(store.SaveProgress(new Habbo { Id = UserId }, RequestFriend, 1, completed: true));
        Assert.Equal(MoveItem.Id, ActiveQuest(connection));

        store.Cancel(UserId, RequestFriend);
        Assert.Equal(MoveItem.Id, ActiveQuest(connection));
    });

    [RoomComponentDatabaseFact]
    public void CancelKeepsTheSavedRowOfACompletedActiveQuest() => WithSchema((database, connection) =>
    {
        connection.Execute("""
            INSERT INTO quests (id, type, level_num, goal_type, goal_data, action, pixel_reward, data_bit, reward_type) VALUES (115, 'social', 3, 10, 1, 'REQUESTFRIEND', 10, '', 0);
            INSERT INTO user_quests (user_id, quest_id, progress) VALUES (7, 115, 1);
            UPDATE user_statistics SET quest_id = 115 WHERE id = 7;
            """);
        var (_, service) = Quests(database);
        var (client, _) = Login(activeQuest: RequestFriend.Id);

        service.Cancel(client, RequestFriend.Id);

        Assert.Equal(new[] { 1 }, connection.Query<int>("SELECT progress FROM user_quests WHERE user_id = 7 AND quest_id = 115"));
        Assert.Equal(0, ActiveQuest(connection));
        Assert.False(new QuestProgressStore(database).TryStart(UserId, RequestFriend, out _));
    });

    [RoomComponentDatabaseFact]
    public void CancellingAClosedActiveQuestKeepsItsSavedRow() => WithSchema((database, connection) =>
    {
        connection.Execute("""
            INSERT INTO quests (id, type, level_num, goal_type, goal_data, action, pixel_reward, data_bit, reward_type, campaign_id) VALUES (30, 'dec26_games', 1, 9, 5, 'CHAT', 10, '', 0, 2);
            INSERT INTO user_quests (user_id, quest_id, progress) VALUES (7, 30, 2);
            UPDATE user_statistics SET quest_id = 30 WHERE id = 7;
            """);
        var (_, service) = Quests(database, Games(2, DateTimeOffset.UtcNow.AddMinutes(-1)));
        var (client, _) = Login(activeQuest: 30);

        service.Cancel(client, 30);

        Assert.Equal(2, SavedProgress(connection, 30));
        Assert.Equal(0, client.GetHabbo().HabboStats!.QuestId);
    });

    [RoomComponentDatabaseFact]
    public void AQuestReloadEndsAnActiveQuestThatIsNoLongerOpen() => WithSchema((database, connection) =>
    {
        connection.Execute("""
            INSERT INTO quests (id, type, level_num, goal_type, goal_data, action, pixel_reward, data_bit, reward_type, campaign_id) VALUES (30, 'dec26_games', 1, 9, 5, 'CHAT', 10, '', 0, 3);
            """);
        var (client, sent) = Login(activeQuest: 30);
        var (manager, _) = Quests(database, [client], Games(2, DateTimeOffset.UtcNow.AddMinutes(-1)), Games(3, DateTimeOffset.UtcNow.AddDays(1)));
        Assert.Equal(30, client.GetHabbo().HabboStats!.QuestId);

        connection.Execute("UPDATE quests SET campaign_id = 2 WHERE id = 30");
        manager.Init();

        Assert.Equal(0, client.GetHabbo().HabboStats!.QuestId);
        Assert.Contains(sent, packet => packet.Header == ServerPacketHeader.QuestAbortedComposer && packet.Payload[0] == 1);
    });

    private static (QuestManager Manager, QuestProgressService Service) Quests(IDatabase database, params Campaign[] campaigns) => Quests(database, [], campaigns);

    private static (QuestManager Manager, QuestProgressService Service) Quests(IDatabase database, List<GameClient> online, params Campaign[] campaigns)
    {
        var store = new QuestProgressStore(database);
        var manager = new QuestManager(database, CatalogSnapshotTestSupport.Proxy<IMessengerDataLoader>((_, _) => null),
            TestLogging.For<QuestManager>(), store, new FixedCampaigns(campaigns), TimeProvider.System, DailyTaskTests.ClientList.Create(online));
        manager.Init();

        return (manager, new QuestProgressService(store, manager));
    }

    private static Campaign Games(int id, DateTimeOffset end) =>
        new(new CampaignId(id), CampaignCode.TryParse("games" + id, out var code) ? code : throw new ArgumentException("code"), "games" + id, Campaign.HotelOwner,
            new(true, null, end), CampaignPromo.None, CampaignContent.Quests, 1, null, end.AddDays(-30));

    private static Dictionary<string, (int Id, bool Started, int Progress)> ListedQuests(byte[] payload)
    {
        var reader = new FlashIncomingPacket { Buffer = payload };
        var quests = new Dictionary<string, (int, bool, int)>();

        for (var count = reader.ReadInt(); count > 0; count--) {
            var category = reader.ReadString();
            reader.ReadInt();
            reader.ReadInt();
            reader.ReadInt();
            var id = reader.ReadInt();
            var started = reader.ReadBool();
            reader.ReadString();
            reader.ReadString();
            reader.ReadInt();
            reader.ReadString();
            var progress = reader.ReadInt();
            reader.ReadInt();
            reader.ReadInt();
            reader.ReadString();
            reader.ReadString();
            reader.ReadBool();
            reader.ReadBool();
            quests[category] = (id, started, progress);
        }

        return quests;
    }

    private static (GameClient Client, List<(uint Header, byte[] Payload)> Sent) Login(int activeQuest = 0)
    {
        var stats = new HabboStats(0, 0, 0, 0, 0, 0, 0, activeQuest, 0, "");

        return HabbiconTestSupport.Client(new Habbo { Id = UserId, HabboStats = stats });
    }

    private static int SavedProgress(MySqlConnection connection, int questId) =>
        connection.QuerySingle<int>("SELECT progress FROM user_quests WHERE user_id = @UserId AND quest_id = @questId", new { UserId, questId });

    private static int ActiveQuest(MySqlConnection connection) =>
        connection.QuerySingle<int>("SELECT quest_id FROM user_statistics WHERE id = @UserId", new { UserId });

    private static void WithSchema(Action<IDatabase, MySqlConnection> test)
    {
        var server = Environment.GetEnvironmentVariable("ROOM_COMPONENT_DATABASE")!;
        using var connection = new MySqlConnection(server);
        connection.Open();
        var schema = "quest_progress_" + Guid.NewGuid().ToString("N");
        connection.Execute($"CREATE DATABASE `{schema}`");

        try {
            connection.Execute($"USE `{schema}`");
            connection.Execute("""
                CREATE TABLE quests (
                    id INT UNSIGNED PRIMARY KEY, type VARCHAR(32) NOT NULL, level_num INT NOT NULL,
                    goal_type INT NOT NULL, goal_data INT UNSIGNED NOT NULL, action VARCHAR(32) NOT NULL,
                    pixel_reward INT NOT NULL, data_bit VARCHAR(2) NOT NULL, reward_type INT NOT NULL,
                    campaign_id INT NULL, opens_after_seconds INT NULL, closes_after_seconds INT NULL);
                CREATE TABLE user_quests (
                    user_id INT NOT NULL, quest_id INT UNSIGNED NOT NULL, progress INT DEFAULT 0,
                    PRIMARY KEY (user_id, quest_id));
                CREATE TABLE users (id INT PRIMARY KEY, credits INT NOT NULL DEFAULT 0);
                INSERT INTO users (id) VALUES (7);
                CREATE TABLE user_currencies (user_id INT, type INT, amount INT, PRIMARY KEY (user_id, type));
                CREATE TABLE user_statistics (id INT PRIMARY KEY, quest_id INT UNSIGNED NOT NULL DEFAULT 0);
                INSERT INTO user_statistics (id) VALUES (7);
                """);
            connection.Execute(File.ReadAllText(HabbiconPacketTests.Repo("Database/Migrations/183_QuestChainCodeAndSortOrder.sql")));

            test(new SchemaDatabase(new MySqlConnectionStringBuilder(server) { Database = schema }.ConnectionString), connection);
        }
        finally {
            connection.Execute("USE information_schema");
            connection.Execute($"DROP DATABASE `{schema}`");
        }
    }

    private sealed class SchemaDatabase(string connectionString) : IDatabase
    {
        public bool IsConnected() => true;
        public IDbConnection Connection() => new MySqlConnection(connectionString);
    }
}
