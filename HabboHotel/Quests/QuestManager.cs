using Dapper;
using Plus.Core;
using System.Collections.Frozen;
using System.Collections.Immutable;
using Microsoft.Extensions.Logging;
using Plus.Communication.Packets.Incoming;
using Plus.Communication.Packets.Outgoing.Notifications;
using Plus.Communication.Packets.Outgoing.Quests;
using Plus.Database;
using Plus.HabboHotel.Campaigns;
using Plus.HabboHotel.Friends;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.Messenger;

namespace Plus.HabboHotel.Quests;

public class QuestManager : IQuestManager, IStartable, IDisposable
{
    // A timer cannot wait longer than about 49 days, so a far quest offset is checked again after this wait.
    private static readonly TimeSpan LongestWait = TimeSpan.FromDays(30);

    private readonly IDatabase _database;
    private readonly IMessengerDataLoader _messengerDataLoader;
    private readonly IQuestProgressStore _progressStore;
    private readonly ILogger<QuestManager> _logger;
    private readonly ICampaigns _campaigns;
    private readonly TimeProvider _clock;
    private readonly IGameClientManager _clients;
    private readonly ITimer _days;
    private long _wakeAtTicks = long.MaxValue;
    private QuestCatalog _catalog = QuestCatalog.Empty;

    public QuestManager(IDatabase database, IMessengerDataLoader messengerDataLoader, ILogger<QuestManager> logger, IQuestProgressStore progressStore,
        ICampaigns campaigns, TimeProvider clock, IGameClientManager clients)
    {
        _database = database;
        _messengerDataLoader = messengerDataLoader;
        _logger = logger;
        _progressStore = progressStore;
        _campaigns = campaigns;
        _clock = clock;
        _clients = clients;
        _days = clock.CreateTimer(_ => OnDay(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    public int StartOrder => 20;
    public Task Start() => Load();

    public void Init() => Load().GetAwaiter().GetResult();

    public Task Reload() => Load();

    private QuestCatalog Catalog => Volatile.Read(ref _catalog);

    private async Task Load()
    {
        using var connection = _database.Connection();
        var quests = await connection.QueryAsync<QuestRow>("SELECT id, campaign_id AS CampaignId, type AS Category, level_num AS Number, goal_type AS GoalType, " +
            "goal_data AS GoalData, action AS Name, pixel_reward AS Reward, data_bit AS DataBit, reward_type AS RewardType, opens_after_seconds AS OpensAfterSeconds, " +
            "closes_after_seconds AS ClosesAfterSeconds, chain_code AS ChainCode, sort_order AS SortOrder FROM quests");
        Swap(quests.Select(quest => new Quest(quest.Id, quest.Category, quest.Number, (QuestType)quest.GoalType, quest.GoalData, quest.Name, quest.Reward,
            quest.DataBit, quest.RewardType, quest.CampaignId is { } campaign ? new QuestSchedule(new CampaignId(campaign), quest.OpensAfterSeconds, quest.ClosesAfterSeconds) : null,
            quest.ChainCode, quest.SortOrder)));

        _logger.LogInformation("Quest Manager -> LOADED");
    }

    /// <summary>Replaces every quest at once, so a reader sees the old or the new quests and never a mix.</summary>
    internal void Swap(IEnumerable<Quest> quests)
    {
        Volatile.Write(ref _catalog, new QuestCatalog(quests));
        Arm();
    }

    private sealed class QuestCatalog
    {
        public static readonly QuestCatalog Empty = new([]);

        public QuestCatalog(IEnumerable<Quest> quests)
        {
            All = [.. quests];
            ById = All.ToDictionary(quest => quest.Id).ToFrozenDictionary();
            CountByCategory = All.CountBy(quest => quest.Category).ToFrozenDictionary();
        }

        public ImmutableArray<Quest> All { get; }
        public FrozenDictionary<int, Quest> ById { get; }
        public FrozenDictionary<string, int> CountByCategory { get; }
    }

    private sealed class QuestRow
    {
        public int Id { get; set; }
        public int? CampaignId { get; set; }
        public string Category { get; set; } = string.Empty;
        public int Number { get; set; }
        public int GoalType { get; set; }
        public int GoalData { get; set; }
        public string Name { get; set; } = string.Empty;
        public int Reward { get; set; }
        public string DataBit { get; set; } = string.Empty;
        public int RewardType { get; set; }
        public int? OpensAfterSeconds { get; set; }
        public int? ClosesAfterSeconds { get; set; }
        public string ChainCode { get; set; } = Quest.MainChain;
        public int SortOrder { get; set; } = 1;
    }

    public IReadOnlyList<Quest> GetQuests() => [.. Catalog.All.OrderBy(quest => quest.Id)];

    public Quest? GetQuest(int id) => Catalog.ById.GetValueOrDefault(id);

    public int GetAmountOfQuestsInCategory(string category) => Catalog.CountByCategory.GetValueOrDefault(category);

    public bool IsOpen(Quest quest) => quest.IsOpen(_campaigns.Book, _clock.GetUtcNow());

    public QuestWireData Wire(GameClient session, Quest quest, QuestWireKind kind = QuestWireKind.Started) =>
        QuestWireDataFactory.Create(session, quest, GetAmountOfQuestsInCategory(quest.Category), quest.ClosesAt(_campaigns.Book), kind, _clock.GetUtcNow());

    /// <summary>Refreshes every online player and waits for the next quest that opens or closes inside its campaign.</summary>
    public void RefreshAll()
    {
        foreach (var session in _clients.GetClients) {
            Refresh(session);
        }

        Arm();
    }

    public void Dispose() => _days.Dispose();

    // The campaign timer wakes at campaign bounds. This one wakes at the quest offsets between them.
    private void Arm()
    {
        var now = _clock.GetUtcNow();
        var book = _campaigns.Book;
        var next = Catalog.All.Select(quest => quest.NextChangeAfter(book, now)).Min();
        Interlocked.Exchange(ref _wakeAtTicks, next?.UtcTicks ?? long.MaxValue);
        _days.Change(next is { } at ? at - now < LongestWait ? at - now : LongestWait : Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    private void OnDay()
    {
        if (Interlocked.Read(ref _wakeAtTicks) <= _clock.GetUtcNow().UtcTicks) {
            RefreshAll();
        }
        else {
            Arm();
        }
    }

    /// <summary>Clears an active quest that is no longer open and sends the quest list again. The saved progress stays.</summary>
    public void Refresh(GameClient session)
    {
        if (session.GetHabbo() is not { HabboStats: { } stats }) {
            return;
        }

        if (GetQuest(stats.QuestId) is { } active && !IsOpen(active)) {
            stats.QuestId = 0;
        }

        GetList(session, null);
    }

    public void ProgressUserQuest(GameClient session, QuestType type, int data = 0)
    {
        if (session == null || session.GetHabbo() == null || session.GetHabbo().HabboStats is not { QuestId: > 0 } stats) {
            return;
        }

        var quest = GetQuest(stats.QuestId);

        if (quest == null || quest.GoalType != type) {
            return;
        }

        var currentProgress = session.GetHabbo().GetQuestProgress(quest.Id);
        var totalProgress = currentProgress;
        var completeQuest = false;

        switch (type) {
            default:
                totalProgress++;

                if (totalProgress >= quest.GoalData) {
                    completeQuest = true;
                }

                break;
            case QuestType.ExploreFindItem:
                if (data != quest.GoalData) {
                    return;
                }

                totalProgress = Convert.ToInt32(quest.GoalData);
                completeQuest = true;
                break;
            case QuestType.StandOn:
                if (data != quest.GoalData) {
                    return;
                }

                totalProgress = Convert.ToInt32(quest.GoalData);
                completeQuest = true;
                break;
            case QuestType.XmasParty:
                totalProgress++;

                if (totalProgress == quest.GoalData) {
                    completeQuest = true;
                }

                break;
            case QuestType.GiveItem:
                if (data != quest.GoalData) {
                    return;
                }

                totalProgress = Convert.ToInt32(quest.GoalData);
                completeQuest = true;
                break;
        }

        SaveAndPublish(session, stats, quest, totalProgress, completeQuest);
    }

    public void SetWiredProgress(GameClient session, Quest quest, int progress)
    {
        if (session?.GetHabbo() is not { HabboStats: { } stats } habbo || stats.QuestId != quest.Id || quest.GoalType != QuestType.CustomWiredAction) {
            return;
        }

        var target = Math.Clamp(progress, 0, quest.GoalData);

        if (target == habbo.GetQuestProgress(quest.Id)) {
            return;
        }

        SaveAndPublish(session, stats, quest, target, quest.IsCompleted(target));
    }

    private void SaveAndPublish(GameClient session, HabboStats stats, Quest quest, int totalProgress, bool completeQuest)
    {
        // Only a write that moves an open saved row counts, so a completed quest never pays again.
        if (!_progressStore.SaveProgress(session.GetHabbo().Id, quest, totalProgress, completeQuest)) {
            stats.QuestId = 0;
            GetList(session, null);

            return;
        }

        session.GetHabbo().Quests[quest.Id] = totalProgress;

        if (!completeQuest) {
            session.Send(new QuestStartedComposer(Wire(session, quest)));

            return;
        }

        _messengerDataLoader.BroadcastStatusUpdate(session.GetHabbo(), MessengerEventTypes.QuestCompleted, $"{quest.Category}.{quest.Name}");
        session.Send(new QuestCompletedComposer(Wire(session, quest, QuestWireKind.Completed)));
        stats.QuestId = 0;
        session.GetHabbo().QuestLastCompleted = quest.Id;
        StartNextInChain(session, stats, quest);
        GetList(session, null);
        PayReward(session, quest);
    }

    // A seasonal chain moves on by itself: the next quest of the chain is accepted as soon as one is completed.
    private void StartNextInChain(GameClient session, HabboStats stats, Quest completed)
    {
        if (completed.ChainCode == Quest.MainChain) {
            return;
        }

        var next = Catalog.All
            .Where(quest => quest.Category == completed.Category && quest.ChainCode == completed.ChainCode && quest.Number > completed.Number)
            .OrderBy(quest => quest.Number)
            .FirstOrDefault();

        // A chain waits for its next quest to open and never skips ahead to a later one.
        if (next == null || !IsOpen(next) || !_progressStore.TryStart(session.GetHabbo().Id, next, out var progress)) {
            return;
        }

        session.GetHabbo().Quests[next.Id] = progress;
        stats.QuestId = next.Id;
    }

    // The reward is paid in the quest's activity point type. A negative type pays no currency, just like Habbo.
    private static void PayReward(GameClient session, Quest quest)
    {
        var habbo = session.GetHabbo();

        if (!ActivityPointType.IsValid(quest.RewardType)) {
            return;
        }

        lock (habbo.WalletSync) {
            if (!habbo.WalletClosed) {
                habbo.Currencies[quest.RewardType] += quest.Reward;
                session.Send(new HabboActivityPointNotificationComposer(habbo.Currencies[quest.RewardType], quest.Reward, quest.RewardType));
            }
        }
    }

    public Quest? GetNextQuestInSeries(string category, int number)
    {
        foreach (var quest in Catalog.All) {
            if (quest.Category == category && quest.Number == number) {
                return quest;
            }
        }

        return null;
    }

    public void GetList(GameClient session, ClientPacket? message)
    {
        var book = _campaigns.Book;
        var now = _clock.GetUtcNow();
        var open = Catalog.All.Where(quest => quest.IsOpen(book, now)).ToList();
        var userQuestGoals = new Dictionary<string, int>();
        // A category without a current quest is listed as empty.
        var userQuests = new Dictionary<string, Quest?>();

        foreach (var quest in open) {
            if (!userQuestGoals.ContainsKey(quest.Category)) {
                userQuestGoals.Add(quest.Category, 1);
                userQuests.Add(quest.Category, null);
            }

            if (quest.Number >= userQuestGoals[quest.Category]) {
                var userProgress = session.GetHabbo().GetQuestProgress(quest.Id);

                if (session.GetHabbo().HabboStats?.QuestId != quest.Id && userProgress >= quest.GoalData) {
                    userQuestGoals[quest.Category] = quest.Number + 1;
                }
            }
        }

        foreach (var quest in open) {
            if (userQuestGoals[quest.Category] == quest.Number) {
                userQuests[quest.Category] = quest;
            }
        }

        var wireQuests = userQuests
            .SelectMany(entry => entry.Value is { } quest ? [Wire(session, quest)] : Array.Empty<QuestWireData>())
            .Concat(userQuests.Where(entry => entry.Value == null).Select(entry => QuestWireDataFactory.Empty(entry.Key)))
            .ToImmutableArray();
        session.Send(new QuestListComposer(new(message != null, wireQuests)));
    }

    public void QuestReminder(GameClient session, int questId)
    {
        var quest = GetQuest(questId);

        if (quest == null) {
            return;
        }

        session.Send(new QuestStartedComposer(Wire(session, quest)));
    }
}
