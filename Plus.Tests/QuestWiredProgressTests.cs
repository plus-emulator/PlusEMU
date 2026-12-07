using System.Reflection;
using Microsoft.Extensions.Logging.Abstractions;
using Plus.Communication.Flash;
using Plus.Communication.Packets.Outgoing;
using Plus.HabboHotel.Friends;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Quests;
using Plus.HabboHotel.Users;
using Xunit;

namespace Plus.Tests;

public sealed class QuestWiredProgressTests
{
    private static readonly Quest Game = new(2370, "dec26_games", 1, QuestType.CustomWiredAction, 1, "1795686837869", 1, "", -1, null, null, "1795686706974");
    private static readonly Quest Hunt = new(2361, "dec26_games", 2, QuestType.CustomWiredAction, 2, "1795687392524", 1, "", -1, null, null, "1795686706974");
    private static readonly Quest Dots = new(2122, "connect_dots26", 1, QuestType.CustomWiredAction, 50, "1775040549468", 50, "", 0, null, null);
    private static readonly Quest Chat = new(5, "social", 1, QuestType.SocialChat, 1, "chat", 5, "", 0, null, null);

    [Fact]
    public void ReachingTheGoalCompletesTheActiveWiredQuestOnce()
    {
        var (manager, store) = Manager(Game);
        var (client, sent) = Client(Game.Id, (Game.Id, 0));

        manager.SetWiredProgress(client, Game, 1);

        Assert.Equal((7, Game.Id, 1, true), Assert.Single(store.Saved));
        Assert.Equal(1, client.GetHabbo().GetQuestProgress(Game.Id));
        Assert.Equal(0, client.GetHabbo().HabboStats!.QuestId);
        Assert.Equal(Game.Id, client.GetHabbo().QuestLastCompleted);
        Assert.Equal([ServerPacketHeader.QuestCompletedComposer], sent.Select(packet => packet.Header).Where(IsQuestPacket));

        manager.SetWiredProgress(client, Game, 1);

        Assert.Single(store.Saved);
    }

    [Fact]
    public void TheCompletedQuestIsSentAsAcceptedWithItsFinalProgress()
    {
        var (manager, _) = Manager(Game);
        var (client, sent) = Client(Game.Id, (Game.Id, 0));

        manager.SetWiredProgress(client, Game, 1);

        var reader = new FlashIncomingPacket { Buffer = sent.Single(packet => packet.Header == ServerPacketHeader.QuestCompletedComposer).Payload };
        Assert.Equal("dec26_games", reader.ReadString());
        Assert.Equal(1, reader.ReadInt());
        reader.ReadInt();
        reader.ReadInt();
        Assert.Equal(Game.Id, reader.ReadInt());
        Assert.True(reader.ReadBool());
        reader.ReadString();
        reader.ReadString();
        reader.ReadInt();
        reader.ReadString();
        Assert.Equal(1, reader.ReadInt());
    }

    [Fact]
    public void CompletingAChainQuestStartsTheNextQuestOfThatChain()
    {
        var (manager, store) = Manager(Game, Hunt);
        var (client, sent) = Client(Game.Id, (Game.Id, 0));

        manager.SetWiredProgress(client, Game, 1);

        Assert.Equal([(7, Hunt.Id)], store.Started);
        Assert.Equal(Hunt.Id, client.GetHabbo().HabboStats!.QuestId);
        Assert.Equal(Game.Id, client.GetHabbo().QuestLastCompleted);
        Assert.Equal([ServerPacketHeader.QuestCompletedComposer, ServerPacketHeader.QuestListComposer],
            sent.Select(packet => packet.Header).Where(header => IsQuestPacket(header) || header == ServerPacketHeader.QuestListComposer));
    }

    [Fact]
    public void CompletingAMainChainQuestLeavesNoQuestActive()
    {
        var next = new Quest(6, "social", 2, QuestType.SocialChat, 1, "chat2", 5, "", 0, null, null);
        var (manager, store) = Manager(Chat, next);
        var (client, _) = Client(Chat.Id, (Chat.Id, 0));

        manager.ProgressUserQuest(client, QuestType.SocialChat);

        Assert.Empty(store.Started);
        Assert.Equal(0, client.GetHabbo().HabboStats!.QuestId);
    }

    [Fact]
    public void ProgressBelowTheGoalIsSavedAndSentWithoutCompleting()
    {
        var (manager, store) = Manager(Dots);
        var (client, sent) = Client(Dots.Id, (Dots.Id, 3));

        manager.SetWiredProgress(client, Dots, 20);

        Assert.Equal((7, Dots.Id, 20, false), Assert.Single(store.Saved));
        Assert.Equal(20, client.GetHabbo().GetQuestProgress(Dots.Id));
        Assert.Equal(Dots.Id, client.GetHabbo().HabboStats!.QuestId);
        Assert.Equal([ServerPacketHeader.QuestStartedComposer], sent.Select(packet => packet.Header).Where(IsQuestPacket));
    }

    [Fact]
    public void ValuesAboveTheGoalCountAsTheGoalAndAnUnchangedValueSendsNothing()
    {
        var (manager, store) = Manager(Dots);
        var (client, sent) = Client(Dots.Id, (Dots.Id, 3));

        manager.SetWiredProgress(client, Dots, 3);
        Assert.Empty(store.Saved);
        Assert.Empty(sent);

        manager.SetWiredProgress(client, Dots, 999);
        Assert.Equal((7, Dots.Id, 50, true), Assert.Single(store.Saved));
    }

    [Fact]
    public void OnlyTheActiveQuestOfTheWiredTypeMoves()
    {
        var (manager, store) = Manager(Game, Dots, Chat);
        var (other, otherSent) = Client(Dots.Id, (Game.Id, 0), (Dots.Id, 0));
        var (chatting, chatSent) = Client(Chat.Id, (Chat.Id, 0));

        manager.SetWiredProgress(other, Game, 1);
        manager.SetWiredProgress(chatting, Chat, 1);

        Assert.Empty(store.Saved);
        Assert.Empty(otherSent);
        Assert.Empty(chatSent);
        Assert.Equal(0, other.GetHabbo().GetQuestProgress(Game.Id));
    }

    [Fact]
    public void ACompletedQuestPaysItsRewardInTheActivityPointTypeItNames()
    {
        var diamonds = new Quest(2200, "gems", 1, QuestType.CustomWiredAction, 2, "1700000000001", 3, "", ActivityPointType.Diamonds, null, null);
        var (manager, _) = Manager(diamonds);
        var (client, sent) = Client(diamonds.Id, (diamonds.Id, 0));
        client.GetHabbo().Duckets = 10;

        manager.SetWiredProgress(client, diamonds, 2);

        Assert.Equal(3, client.GetHabbo().Diamonds);
        Assert.Equal(10, client.GetHabbo().Duckets);
        Assert.Equal([(3, 3, ActivityPointType.Diamonds)], PointNotifications(sent));
    }

    [Fact]
    public void ACompletedQuestOfTheDefaultTypePaysDuckets()
    {
        var (manager, _) = Manager(Dots);
        var (client, sent) = Client(Dots.Id, (Dots.Id, 0));
        client.GetHabbo().Duckets = 10;

        manager.SetWiredProgress(client, Dots, 50);

        Assert.Equal(60, client.GetHabbo().Duckets);
        Assert.Equal([(60, 50, ActivityPointType.Duckets)], PointNotifications(sent));
    }

    [Fact]
    public void ACompletedQuestWithRewardTypeMinusOnePaysNoCurrency()
    {
        var (manager, store) = Manager(Game);
        var (client, sent) = Client(Game.Id, (Game.Id, 0));
        client.GetHabbo().Duckets = 10;

        manager.SetWiredProgress(client, Game, 1);

        Assert.Single(store.Saved);
        Assert.Equal(10, client.GetHabbo().Duckets);
        Assert.Equal([new KeyValuePair<int, int>(ActivityPointType.Duckets, 10)], client.GetHabbo().Currencies.Snapshot());
        Assert.Empty(PointNotifications(sent));
    }

    private static (int Balance, int Amount, int Type)[] PointNotifications(List<(uint Header, byte[] Payload)> sent) =>
        [.. sent.Where(packet => packet.Header == ServerPacketHeader.HabboActivityPointNotificationComposer).Select(packet =>
        {
            var reader = new FlashIncomingPacket { Buffer = packet.Payload };

            return (reader.ReadInt(), reader.ReadInt(), reader.ReadInt());
        })];

    private static bool IsQuestPacket(uint header) => header is ServerPacketHeader.QuestStartedComposer or ServerPacketHeader.QuestCompletedComposer;

    private static (QuestManager Manager, Store Store) Manager(params Quest[] quests)
    {
        var store = new Store();
        var messenger = CatalogSnapshotTestSupport.Proxy<IMessengerDataLoader>((_, _) => null);
        var manager = new QuestManager(null!, messenger, NullLogger<QuestManager>.Instance, store);
        var loaded = (Dictionary<int, Quest>)typeof(QuestManager).GetField("_quests", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(manager)!;
        var counts = (Dictionary<string, int>)typeof(QuestManager).GetField("_questCount", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(manager)!;

        foreach (var quest in quests) {
            loaded.Add(quest.Id, quest);
            counts[quest.Category] = counts.GetValueOrDefault(quest.Category) + 1;
        }

        return (manager, store);
    }

    private static (GameClient Client, List<(uint Header, byte[] Payload)> Sent) Client(int activeQuest, params (int Quest, int Progress)[] progress)
    {
        var stats = new HabboStats(0, 0, 0, 0, 0, 0, 0, activeQuest, 0, "");
        var habbo = new Habbo { Id = 7, HabboStats = stats, Quests = progress.ToDictionary(pair => pair.Quest, pair => pair.Progress) };

        return HabbiconTestSupport.Client(habbo);
    }

    private sealed class Store : IQuestProgressStore
    {
        public List<(int UserId, int QuestId, int Progress, bool Completed)> Saved { get; } = [];
        public List<(int UserId, int QuestId)> Started { get; } = [];
        public bool TryStart(int userId, Quest quest, out int progress)
        {
            Started.Add((userId, quest.Id));
            progress = 0;

            return true;
        }
        public void Cancel(int userId, Quest quest) => throw new NotSupportedException();
        public bool SaveProgress(int userId, Quest quest, int progress, bool completed)
        {
            Saved.Add((userId, quest.Id, progress, completed));

            return true;
        }
    }
}
