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
    private readonly Lock _arming = new();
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

    public void Init()
    {
        Load().GetAwaiter().GetResult();
        RefreshAll();
    }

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
            ByCategory = All.GroupBy(quest => quest.Category).ToFrozenDictionary(group => group.Key, group => group.OrderBy(quest => quest.Number).ToImmutableArray());
        }

        public ImmutableArray<Quest> All { get; }
        public FrozenDictionary<int, Quest> ById { get; }
        public FrozenDictionary<string, int> CountByCategory { get; }
        public FrozenDictionary<string, ImmutableArray<Quest>> ByCategory { get; }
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
        try {
            foreach (var session in _clients.GetClients) {
                try {
                    Refresh(session);
                }
                catch (Exception exception) {
                    _logger.LogError(exception, "Refreshing the quests of one player failed.");
                }
            }
        }
        finally {
            Arm();
        }
    }

    public void Dispose() => _days.Dispose();

    // The campaign timer wakes at campaign bounds. This one wakes at the quest offsets between them.
    // One arm at a time, so an arm that read an older book cannot overwrite the wait of a newer one.
    private void Arm()
    {
        lock (_arming) {
            var now = _clock.GetUtcNow();
            var book = _campaigns.Book;
            var next = Catalog.All.Select(quest => quest.NextChangeAfter(book, now)).Min();
            Interlocked.Exchange(ref _wakeAtTicks, next?.UtcTicks ?? long.MaxValue);
            _days.Change(next is { } at ? at - now < LongestWait ? at - now : LongestWait : Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }
    }

    private void OnDay()
    {
        try {
            if (Interlocked.Read(ref _wakeAtTicks) <= _clock.GetUtcNow().UtcTicks) {
                RefreshAll();
            }
            else {
                Arm();
            }
        }
        catch (Exception exception) {
            _logger.LogError(exception, "The quest day timer failed.");
        }
    }

    /// <summary>Cancels an active quest that is no longer open as expired and sends the quest list again. The saved progress stays.</summary>
    public void Refresh(GameClient session)
    {
        if (session.GetHabbo() is not { HabboStats: { } stats }) {
            return;
        }

        if (GetQuest(stats.QuestId) is { } active && !IsOpen(active)) {
            EndExpired(session, active);
        }

        GetList(session, null);
    }

    /// <summary>Ends the player's active quest because it closed. The client shows that it expired, just like Habbo. The saved progress stays.</summary>
    public bool EndExpired(GameClient session, Quest quest)
    {
        if (session.GetHabbo()?.HabboStats is not { } stats || !stats.TryClearQuest(quest.Id)) {
            return false;
        }

        session.Send(new QuestAbortedComposer(Wire(session, quest), expired: true));

        return true;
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
        if (!IsOpen(quest)) {
            EndExpired(session, quest);
            GetList(session, null);

            return;
        }

        // Only a write that moves an open saved row counts, so a completed quest never pays again.
        if (!_progressStore.SaveProgress(session.GetHabbo().Id, quest, totalProgress, completeQuest)) {
            stats.TryClearQuest(quest.Id);
            GetList(session, null);

            return;
        }

        session.GetHabbo().Quests[quest.Id] = totalProgress;

        if (!completeQuest) {
            // The quest timer may end the quest while the save runs; the client then must not see it as active again.
            if (stats.QuestId == quest.Id) {
                session.Send(new QuestStartedComposer(Wire(session, quest)));
            }

            return;
        }

        _messengerDataLoader.BroadcastStatusUpdate(session.GetHabbo(), MessengerEventTypes.QuestCompleted, $"{quest.Category}.{quest.Name}");
        session.Send(new QuestCompletedComposer(Wire(session, quest, QuestWireKind.Completed)));
        session.GetHabbo().QuestLastCompleted = quest.Id;

        // A quest that the player started during the save stays active.
        if (stats.TryClearQuest(quest.Id)) {
            StartNextInChain(session, stats, quest);
        }

        GetList(session, null);
        PayReward(session, quest);
    }

    // A seasonal chain moves on by itself: the next quest of the chain is accepted as soon as one is completed.
    private void StartNextInChain(GameClient session, HabboStats stats, Quest completed)
    {
        if (completed.ChainCode == Quest.MainChain) {
            return;
        }

        var book = _campaigns.Book;
        var now = _clock.GetUtcNow();
        var next = Catalog.ByCategory.GetValueOrDefault(completed.Category, [])
            .FirstOrDefault(quest => quest.ChainCode == completed.ChainCode && quest.Number > completed.Number && !quest.IsEndedAt(book, now));

        // A chain passes quests whose window has ended, and waits for a next quest that has not opened yet.
        if (next == null || !next.IsOpen(book, now) || !_progressStore.TryStart(session.GetHabbo().Id, next, out var progress)) {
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
        var habbo = session.GetHabbo();
        var catalog = Catalog;
        // A category is listed while any of its quests is open. Without an open current quest it is listed as empty.
        var userQuests = new Dictionary<string, Quest?>();

        foreach (var quest in catalog.All) {
            if (userQuests.ContainsKey(quest.Category) || !quest.IsOpen(book, now)) {
                continue;
            }

            var current = CurrentQuest(catalog.ByCategory[quest.Category], habbo, book, now);
            userQuests.Add(quest.Category, current != null && current.IsOpen(book, now) ? current : null);
        }

        var wireQuests = userQuests
            .SelectMany(entry => entry.Value is { } quest ? [Wire(session, quest)] : Array.Empty<QuestWireData>())
            .Concat(userQuests.Where(entry => entry.Value == null).Select(entry => QuestWireDataFactory.Empty(entry.Key)))
            .ToImmutableArray();
        session.Send(new QuestListComposer(new(message != null, wireQuests)));
    }

    // The current quest is the first one the player has not finished whose window has not ended, so a missed week does not block the next one.
    private static Quest? CurrentQuest(ImmutableArray<Quest> category, Habbo habbo, CampaignBook book, DateTimeOffset now) =>
        category.FirstOrDefault(quest => !(habbo.HabboStats?.QuestId != quest.Id && habbo.GetQuestProgress(quest.Id) >= quest.GoalData) && !quest.IsEndedAt(book, now));

    public void QuestReminder(GameClient session, int questId)
    {
        var quest = GetQuest(questId);

        if (quest == null) {
            return;
        }

        if (!IsOpen(quest)) {
            if (EndExpired(session, quest)) {
                GetList(session, null);
            }

            return;
        }

        if (session.GetHabbo()?.HabboStats?.QuestId == quest.Id) {
            session.Send(new QuestStartedComposer(Wire(session, quest)));
        }
    }
}
