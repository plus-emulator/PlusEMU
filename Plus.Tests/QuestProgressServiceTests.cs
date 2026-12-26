using System.Buffers.Binary;
using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Plus.Communication.Flash;
using Plus.Communication.Packets.Incoming;
using Plus.Communication.Packets.Outgoing;
using Plus.Communication.Revisions;
using Plus.HabboHotel.Campaigns;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Quests;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Friends;
using Plus.HabboHotel.Users;
using Plus.Plugin;
using Xunit;

namespace Plus.Tests;

public sealed class QuestProgressServiceTests
{
    [Fact]
    public void StartCommitsBeforePublishingQuestStateAndPackets()
    {
        var quest = TestQuest(3, "social", 1);
        var manager = new QuestManagerFake(quest);
        var (client, sent) = Client(7);
        var store = new RecordingStore(() => Assert.Equal(0, Assert.IsType<HabboStats>(client.GetHabbo().HabboStats).QuestId));

        new QuestProgressService(store, manager).Start(client, quest.Id);

        Assert.Equal((7, quest.Id), Assert.Single(store.Starts));
        Assert.Equal(quest.Id, Assert.IsType<HabboStats>(client.GetHabbo().HabboStats).QuestId);
        Assert.Equal(1, manager.ListRequests);
        Assert.Single(sent);
    }

    [Fact]
    public void RefusedStartLeavesNoActiveQuestAndRefreshesTheList()
    {
        var quest = TestQuest(3, "social", 1);
        var manager = new QuestManagerFake(quest);
        var (client, sent) = Client(7);
        var store = new RecordingStore { Result = (false, 1) };

        new QuestProgressService(store, manager).Start(client, quest.Id);

        Assert.Equal(0, Assert.IsType<HabboStats>(client.GetHabbo().HabboStats).QuestId);
        Assert.Equal(1, client.GetHabbo().GetQuestProgress(quest.Id));
        Assert.Equal(1, manager.ListRequests);
        Assert.Empty(sent);
    }

    [Fact]
    public void StartUsesTheSavedProgressOfAQuestInProgress()
    {
        var quest = new Quest(3, "room_builder", 1, QuestType.FurniMove, 3, "MOVEITEM", 10, "", 0, null);
        var manager = new QuestManagerFake(quest);
        var (client, _) = Client(7);
        var store = new RecordingStore { Result = (true, 2) };

        new QuestProgressService(store, manager).Start(client, quest.Id);

        Assert.Equal(quest.Id, Assert.IsType<HabboStats>(client.GetHabbo().HabboStats).QuestId);
        Assert.Equal(2, client.GetHabbo().GetQuestProgress(quest.Id));
    }

    [Fact]
    public void StartWithoutLoadedStatisticsWritesNothing()
    {
        var quest = TestQuest(3, "social", 1);
        var manager = new QuestManagerFake(quest);
        var (client, sent) = Client(7);
        client.GetHabbo().HabboStats = null;
        var store = new RecordingStore();

        new QuestProgressService(store, manager).Start(client, quest.Id);

        Assert.Empty(store.Starts);
        Assert.Equal(0, manager.ListRequests);
        Assert.Empty(sent);
    }

    [Fact]
    public void PersistenceFailureDoesNotPublishStart()
    {
        var quest = TestQuest(3, "social", 1);
        var manager = new QuestManagerFake(quest);
        var (client, sent) = Client(7);
        var store = new RecordingStore { Fail = true };

        Assert.Throws<InvalidOperationException>(() => new QuestProgressService(store, manager).Start(client, quest.Id));
        Assert.Equal(0, Assert.IsType<HabboStats>(client.GetHabbo().HabboStats).QuestId);
        Assert.Equal(0, manager.ListRequests);
        Assert.Empty(sent);
    }

    [Fact]
    public void CancelFailureLeavesActiveQuestPublished()
    {
        var quest = TestQuest(3, "social", 1);
        var manager = new QuestManagerFake(quest);
        var (client, sent) = Client(7, quest.Id);
        var store = new RecordingStore { Fail = true };

        Assert.Throws<InvalidOperationException>(() => new QuestProgressService(store, manager).Cancel(client, quest.Id));
        Assert.Equal(quest.Id, Assert.IsType<HabboStats>(client.GetHabbo().HabboStats).QuestId);
        Assert.Equal(0, manager.ListRequests);
        Assert.Empty(sent);
    }

    [Fact]
    public void StartNextRequiresRoomAndSelectsNextQuestInSeries()
    {
        var completed = TestQuest(3, "social", 1);
        var next = TestQuest(4, "social", 2);
        var manager = new QuestManagerFake(completed, next);
        var (client, _) = Client(7);
        client.GetHabbo().QuestLastCompleted = completed.Id;
        var store = new RecordingStore();
        var service = new QuestProgressService(store, manager);

        service.StartNext(client);
        Assert.Empty(store.Starts);

        client.GetHabbo().CurrentRoom = (Room)RuntimeHelpers.GetUninitializedObject(typeof(Room));
        service.StartNext(client);

        Assert.Equal((7, next.Id), Assert.Single(store.Starts));
        Assert.Equal((completed.Category, completed.Number + 1), manager.NextRequest);
    }

    [Fact]
    public void ProgressPersistenceFailureLeavesMemoryAndPacketsUnchanged()
    {
        var quest = new Quest(3, "social", 1, QuestType.SocialChat, 5, "chat", 5, "", 3, null);
        var store = new RecordingStore { Fail = true };
        var manager = new QuestManager(null!, null!, NullLogger<QuestManager>.Instance, store, new FixedCampaigns(), TimeProvider.System, DailyTaskTests.ClientList.Create([]));
        manager.Swap([quest]);
        var (client, sent) = Client(7, quest.Id);
        client.GetHabbo().Quests[quest.Id] = 1;

        Assert.Throws<InvalidOperationException>(() => manager.ProgressUserQuest(client, QuestType.SocialChat));

        Assert.Equal(1, client.GetHabbo().Quests[quest.Id]);
        Assert.Equal(quest.Id, Assert.IsType<HabboStats>(client.GetHabbo().HabboStats).QuestId);
        Assert.Empty(sent);
    }

    private static readonly DateTimeOffset Now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
    private static readonly CampaignId GamesId = new(2);

    [Fact]
    public void ProgressAfterTheEndIsRefusedAndTheQuestExpiresWithItsRowKept()
    {
        var quest = GamesQuest(30, goal: 3);
        var (manager, store, _, _) = Live([quest], end: Now);
        var (client, sent) = Client(7, quest.Id);
        client.GetHabbo().Quests[quest.Id] = 1;

        manager.ProgressUserQuest(client, QuestType.SocialChat);

        Assert.Empty(store.Progress);
        Assert.Empty(store.Cancels);
        Assert.Equal(1, client.GetHabbo().GetQuestProgress(quest.Id));
        Assert.Equal(0, client.GetHabbo().HabboStats!.QuestId);
        Assert.Equal([(true, quest.Id)], Cancelled(sent));
        Assert.DoesNotContain(sent, packet => packet.Header == ServerPacketHeader.QuestStartedComposer);
    }

    [Fact]
    public void CompletionAfterTheEndPaysNoRewardAndSendsNoCompletion()
    {
        var quest = GamesQuest(30, goal: 2);
        var (manager, store, _, _) = Live([quest], end: Now);
        var (client, sent) = Client(7, quest.Id);
        client.GetHabbo().Quests[quest.Id] = 1;

        manager.ProgressUserQuest(client, QuestType.SocialChat);

        Assert.Empty(store.Progress);
        Assert.Equal(0, client.GetHabbo().Duckets);
        Assert.Equal(0, client.GetHabbo().QuestLastCompleted);
        Assert.DoesNotContain(sent, packet => packet.Header is ServerPacketHeader.QuestCompletedComposer or ServerPacketHeader.HabboActivityPointNotificationComposer);
    }

    [Fact]
    public void WiredProgressAfterTheEndIsRefused()
    {
        var quest = new Quest(31, "dec26_games", 1, QuestType.CustomWiredAction, 2, "wired", 5, "", 0, new(GamesId));
        var (manager, store, _, _) = Live([quest], end: Now);
        var (client, sent) = Client(7, quest.Id);

        manager.SetWiredProgress(client, quest, 2);

        Assert.Empty(store.Progress);
        Assert.Equal(0, client.GetHabbo().GetQuestProgress(quest.Id));
        Assert.Equal([(true, quest.Id)], Cancelled(sent));
    }

    [Theory]
    [InlineData(5, true)]
    [InlineData(1, true)]
    [InlineData(0, false)]
    [InlineData(-1, false)]
    public void TheLastActionCompletesOnlyBeforeTheEnd(int secondsBeforeEnd, bool completes)
    {
        var quest = GamesQuest(30, goal: 2);
        var (manager, store, _, _) = Live([quest], end: Now.AddSeconds(secondsBeforeEnd));
        var (client, sent) = Client(7, quest.Id);
        client.GetHabbo().Quests[quest.Id] = 1;

        manager.ProgressUserQuest(client, QuestType.SocialChat);

        Assert.Equal(completes ? [(7, quest.Id, 2, true)] : new List<(int, int, int, bool)>(), store.Progress);
        Assert.Equal(completes, sent.Any(packet => packet.Header == ServerPacketHeader.QuestCompletedComposer));
        Assert.Equal(completes ? 5 : 0, client.GetHabbo().Duckets);
    }

    [Fact]
    public void ADayQuestPastItsOwnCloseStopsWhileTheNextDayStillCounts()
    {
        var closed = new Quest(40, "xmas2012_1", 1, QuestType.SocialChat, 3, "door1", 0, "", 0, new(GamesId, null, 3600));
        var open = new Quest(41, "xmas2012_2", 2, QuestType.SocialChat, 3, "door2", 0, "", 0, new(GamesId, 3600, 7200));
        var (manager, store, _, _) = Live([closed, open], end: Now.AddDays(10), start: Now.AddSeconds(-3600));
        var (late, lateSent) = Client(7, closed.Id);
        var (onTime, _) = Client(8, open.Id);

        manager.ProgressUserQuest(late, QuestType.SocialChat);
        manager.ProgressUserQuest(onTime, QuestType.SocialChat);

        Assert.Equal([(8, open.Id, 1, false)], store.Progress);
        Assert.Equal([(true, closed.Id)], Cancelled(lateSent));
    }

    [Fact]
    public void ProgressResumesFromTheSameCountAfterAProlong()
    {
        var quest = GamesQuest(30, goal: 5);
        var (manager, store, campaigns, _) = Live([quest], end: Now);
        var (client, _) = Client(7, quest.Id);
        client.GetHabbo().Quests[quest.Id] = 2;
        manager.ProgressUserQuest(client, QuestType.SocialChat);

        campaigns.Book = new([Games(new(true, null, Now.AddDays(1)))]);
        store.Result = (true, 2);
        new QuestProgressService(store, manager).Start(client, quest.Id);
        manager.ProgressUserQuest(client, QuestType.SocialChat);

        Assert.Equal(quest.Id, client.GetHabbo().HabboStats!.QuestId);
        Assert.Equal([(7, quest.Id, 3, false)], store.Progress);
        Assert.Empty(store.Cancels);
    }

    [Fact]
    public void APermanentQuestStillCountsAfterACampaignEnds()
    {
        var permanent = new Quest(3, "social", 1, QuestType.SocialChat, 5, "chat", 5, "", 0, null);
        var (manager, store, _, _) = Live([permanent, GamesQuest(30, goal: 3)], end: Now);
        var (client, sent) = Client(7, permanent.Id);

        manager.ProgressUserQuest(client, QuestType.SocialChat);

        Assert.Equal([(7, permanent.Id, 1, false)], store.Progress);
        Assert.Empty(Cancelled(sent));
    }

    [Fact]
    public void CancellingAnExpiredQuestKeepsItsRow()
    {
        var quest = GamesQuest(30, goal: 3);
        var (manager, store, _, _) = Live([quest], end: Now);
        var (client, sent) = Client(7, quest.Id);
        client.GetHabbo().Quests[quest.Id] = 1;

        new QuestProgressService(store, manager).Cancel(client, quest.Id);

        Assert.Empty(store.Cancels);
        Assert.Equal(0, client.GetHabbo().HabboStats!.QuestId);
        Assert.Equal([(true, quest.Id)], Cancelled(sent));
    }

    [Fact]
    public void CancellingAnOpenQuestStillDropsItsUnfinishedRow()
    {
        var quest = GamesQuest(30, goal: 3);
        var (manager, store, _, _) = Live([quest], end: Now.AddDays(1));
        var (client, sent) = Client(7, quest.Id);

        new QuestProgressService(store, manager).Cancel(client, quest.Id);

        Assert.Equal([quest.Id], store.Cancels);
        Assert.Equal([(false, quest.Id)], Cancelled(sent));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheExpiredAlertGoesOutOnceWhenARefusedActionAndTheQuestTimerBothEndTheQuest(bool actionFirst)
    {
        var quest = GamesQuest(30, goal: 3);
        var clients = new List<GameClient>();
        var (manager, store, _, _) = Live([quest], end: Now, clients);
        var (client, sent) = Client(7, quest.Id);
        clients.Add(client);

        if (actionFirst) {
            manager.ProgressUserQuest(client, QuestType.SocialChat);
            manager.RefreshAll();
        }
        else {
            manager.RefreshAll();
            manager.ProgressUserQuest(client, QuestType.SocialChat);
        }

        Assert.Equal([(true, quest.Id)], Cancelled(sent));
        Assert.Empty(store.Progress);
    }

    [Fact]
    public void AQuestTimerEndingTheQuestDuringTheSaveSendsNoProgressUpdate()
    {
        var quest = GamesQuest(30, goal: 5);
        var clients = new List<GameClient>();
        var (manager, store, _, clock) = Live([quest], end: Now.AddMilliseconds(5), clients);
        var (client, sent) = Client(7, quest.Id);
        clients.Add(client);
        store.OnSave = () =>
        {
            clock.Advance(TimeSpan.FromMilliseconds(10));
            manager.RefreshAll();
        };

        manager.ProgressUserQuest(client, QuestType.SocialChat);

        Assert.Equal([(true, quest.Id)], Cancelled(sent));
        Assert.Equal(0, client.GetHabbo().HabboStats!.QuestId);
        Assert.DoesNotContain(sent, packet => packet.Header == ServerPacketHeader.QuestStartedComposer);
    }

    [Fact]
    public void EnteringARoomWithAnEndedQuestExpiresItInsteadOfRemindingIt()
    {
        var quest = GamesQuest(30, goal: 3);
        var (manager, _, _, _) = Live([quest], end: Now);
        var (client, sent) = Client(7, quest.Id);

        manager.QuestReminder(client, quest.Id);

        Assert.Equal([(true, quest.Id)], Cancelled(sent));
        Assert.Equal(0, client.GetHabbo().HabboStats!.QuestId);
        Assert.DoesNotContain(sent, packet => packet.Header == ServerPacketHeader.QuestStartedComposer);
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(true, 2)]
    [InlineData(false, 1)]
    public void AQuestStartedDuringTheSaveOfAnotherStaysActive(bool saved, int goal)
    {
        var quest = new Quest(30, "dec26_games", 1, QuestType.SocialChat, goal, "chat", 5, "", 0, new(GamesId), "chain");
        var next = new Quest(31, "dec26_games", 2, QuestType.SocialChat, 1, "chat", 5, "", 0, new(GamesId), "chain");
        var (manager, store, _, _) = Live([quest, next], end: Now.AddDays(1));
        var (client, _) = Client(7, quest.Id);
        store.Saves = saved;
        store.OnSave = () => client.GetHabbo().HabboStats!.QuestId = 99;

        manager.ProgressUserQuest(client, QuestType.SocialChat);

        Assert.Equal(99, client.GetHabbo().HabboStats!.QuestId);
        Assert.Empty(store.Starts);
    }

    [Fact]
    public void AQuestThatEndsDuringItsStartIsNotActive()
    {
        var quest = GamesQuest(30, goal: 3);
        var (manager, _, _, clock) = Live([quest], end: Now.AddMilliseconds(5));
        var (client, sent) = Client(7);

        new QuestProgressService(new RecordingStore(() => clock.Advance(TimeSpan.FromMilliseconds(10))), manager).Start(client, quest.Id);

        Assert.Equal(0, client.GetHabbo().HabboStats!.QuestId);
        Assert.DoesNotContain(sent, packet => packet.Header == ServerPacketHeader.QuestStartedComposer);
        Assert.Contains(sent, packet => packet.Header == ServerPacketHeader.QuestListComposer);
    }

    [Theory]
    [InlineData("campaign")]
    [InlineData("day")]
    public void ProgressBeforeTheQuestOpensIsRefused(string opensLater)
    {
        var quest = opensLater == "day"
            ? new Quest(30, "dec26_games", 1, QuestType.SocialChat, 5, "chat", 5, "", 0, new(GamesId, 3600))
            : GamesQuest(30, goal: 5);
        var (manager, store, campaigns, _) = Live([quest], end: Now.AddDays(10), start: Now.AddSeconds(-60));

        if (opensLater == "campaign") {
            campaigns.Book = new([Games(new(true, Now.AddHours(1), Now.AddDays(10)))]);
        }

        var (client, sent) = Client(7, quest.Id);

        manager.ProgressUserQuest(client, QuestType.SocialChat);

        Assert.Empty(store.Progress);
        Assert.Equal(0, client.GetHabbo().HabboStats!.QuestId);
        Assert.Equal([(true, quest.Id)], Cancelled(sent));
    }

    [Fact]
    public void ACancelThatNamesAnotherQuestLeavesTheActiveQuest()
    {
        var quest = GamesQuest(30, goal: 3);
        var (manager, store, _, _) = Live([quest], end: Now.AddDays(1));
        var (client, sent) = Client(7, quest.Id);

        new QuestProgressService(store, manager).Cancel(client, 31);

        Assert.Empty(store.Cancels);
        Assert.Equal(quest.Id, client.GetHabbo().HabboStats!.QuestId);
        Assert.Empty(Cancelled(sent));
    }

    [Fact]
    public void ARefusedActionAndTheQuestTimerAtTheSameTimeSendOneAlert()
    {
        var quest = GamesQuest(30, goal: 5);
        var (manager, store, _, _) = Live([quest], end: Now);

        for (var round = 0; round < 300; round++) {
            var (client, alerts) = CountingClient(7, quest.Id);
            using var gate = new Barrier(2);
            var action = Task.Run(() => { gate.SignalAndWait(); manager.ProgressUserQuest(client, QuestType.SocialChat); });
            var timer = Task.Run(() => { gate.SignalAndWait(); manager.Refresh(client); });
            Task.WaitAll(action, timer);

            Assert.Equal(1, alerts());
        }

        Assert.Empty(store.Progress);
    }

    private static Quest GamesQuest(int id, int goal) => new(id, "dec26_games", 1, QuestType.SocialChat, goal, "chat", 5, "", 0, new(GamesId));

    private static Campaign Games(CampaignWindow window) =>
        new(GamesId, CampaignCode.TryParse("dec26_games", out var code) ? code : throw new ArgumentException("code"), "dec26_games", Campaign.HotelOwner,
            window, CampaignPromo.None, CampaignContent.Quests, 1, null, Now.AddDays(-30));

    private static (QuestManager Manager, RecordingStore Store, FixedCampaigns Campaigns, FakeTimeProvider Clock) Live(Quest[] quests, DateTimeOffset end,
        List<GameClient>? clients = null, DateTimeOffset? start = null)
    {
        var clock = new FakeTimeProvider(Now);
        var campaigns = new FixedCampaigns(Games(new(true, start, end)));
        var store = new RecordingStore();
        var manager = new QuestManager(null!, CatalogSnapshotTestSupport.Proxy<IMessengerDataLoader>((_, _) => null), NullLogger<QuestManager>.Instance, store,
            campaigns, clock, DailyTaskTests.ClientList.Create(clients ?? []));
        manager.Swap(quests);

        return (manager, store, campaigns, clock);
    }

    private static (FlashGameClient Client, Func<int> Alerts) CountingClient(int userId, int questId)
    {
        var alerts = 0;
        var headers = typeof(ServerPacketHeader).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Select(field => (uint)field.GetRawConstantValue()!).Where(id => id > 0).ToDictionary(id => id, id => id);
        var client = new FlashGameClient(TestGameServer.Instance, new FlashPacketFactory(), TestLogging.GameClient)
        {
            Revision = new Revision { InternalIdToOutgoingIdMapping = headers },
            SendCallback = args =>
            {
                var bytes = args.MemoryBuffer.ToArray();

                if (BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(4, 2)) == ServerPacketHeader.QuestAbortedComposer && bytes[6] == 1) {
                    Interlocked.Increment(ref alerts);
                }

                return true;
            }
        };
        client.SetHabbo(new Habbo { Id = userId, HabboStats = new HabboStats(0, 0, 0, 0, 0, 0, 0, questId, 0, "") });

        return (client, () => Volatile.Read(ref alerts));
    }

    private static List<(bool Expired, int QuestId)> Cancelled(List<(uint Header, byte[] Payload)> sent) =>
        [.. sent.Where(packet => packet.Header == ServerPacketHeader.QuestAbortedComposer).Select(packet =>
        {
            var reader = new FlashIncomingPacket { Buffer = packet.Payload };
            var expired = reader.ReadBool();
            reader.ReadString();
            reader.ReadInt();
            reader.ReadInt();
            reader.ReadInt();

            return (expired, reader.ReadInt());
        })];

    private static (FlashGameClient Client, List<(uint Header, byte[] Payload)> Sent) Client(int userId, int questId = 0)
    {
        var stats = new HabboStats(0, 0, 0, 0, 0, 0, 0, questId, 0, "");

        return HabbiconTestSupport.Client(new() { Id = userId, HabboStats = stats });
    }

    private static Quest TestQuest(int id, string category, int number) =>
        new(id, category, number, QuestType.SocialChat, 1, "chat", 5, "", 3, null);

    private sealed class RecordingStore(Action? beforeStart = null) : IQuestProgressStore
    {
        public bool Fail { get; init; }
        public (bool Started, int Progress) Result { get; set; } = (true, 0);
        public List<int> Cancels { get; } = [];
        public Action? OnSave { get; set; }
        public bool Saves { get; set; } = true;
        public List<(int UserId, int QuestId)> Starts { get; } = [];
        public List<(int UserId, int QuestId, int Progress, bool Completed)> Progress { get; } = [];
        public bool TryStart(int userId, Quest quest, out int progress)
        {
            beforeStart?.Invoke();

            if (Fail) {
                throw new InvalidOperationException("forced failure");
            }

            Starts.Add((userId, quest.Id));
            progress = Result.Progress;

            return Result.Started;
        }
        public void Cancel(int userId, Quest quest)
        {
            if (Fail) {
                throw new InvalidOperationException("forced failure");
            }

            Cancels.Add(quest.Id);
        }
        public bool SaveProgress(Habbo user, Quest quest, int progress, bool completed)
        {
            if (Fail) {
                throw new InvalidOperationException("forced failure");
            }

            OnSave?.Invoke();
            Progress.Add((user.Id, quest.Id, progress, completed));

            if (Saves && completed && ActivityPointType.IsValid(quest.RewardType)) {
                user.Currencies[quest.RewardType] += quest.Reward;
            }

            return Saves;
        }
    }

    private sealed class QuestManagerFake(params Quest[] quests) : IQuestManager
    {
        private readonly Dictionary<int, Quest> _quests = quests.ToDictionary(quest => quest.Id);
        public int ListRequests { get; private set; }
        public (string Category, int Number)? NextRequest { get; private set; }
        public Quest GetQuest(int id) => _quests.GetValueOrDefault(id)!;
        public Quest GetNextQuestInSeries(string category, int number)
        {
            NextRequest = (category, number);

            return _quests.Values.SingleOrDefault(quest => quest.Category == category && quest.Number == number)!;
        }
        public void GetList(GameClient session, ClientPacket? message) => ListRequests++;
        public int GetAmountOfQuestsInCategory(string category) => _quests.Values.Count(quest => quest.Category == category);
        public void Init() { }
        public void ProgressUserQuest(GameClient session, QuestType type, int data = 0) => throw new NotSupportedException();
        public void QuestReminder(GameClient session, int questId) => throw new NotSupportedException();
    }
}
