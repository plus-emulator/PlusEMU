using System.Reflection;
using Microsoft.Extensions.Logging.Abstractions;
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
        Assert.Equal([ServerPacketHeader.QuestStartedComposer, ServerPacketHeader.QuestCompletedComposer], sent.Select(packet => packet.Header).Where(IsQuestPacket).Take(2));

        manager.SetWiredProgress(client, Game, 1);

        Assert.Single(store.Saved);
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
        public bool TryStart(int userId, Quest quest, out int progress) => throw new NotSupportedException();
        public void Cancel(int userId, Quest quest) => throw new NotSupportedException();
        public bool SaveProgress(int userId, Quest quest, int progress, bool completed)
        {
            Saved.Add((userId, quest.Id, progress, completed));

            return true;
        }
    }
}
