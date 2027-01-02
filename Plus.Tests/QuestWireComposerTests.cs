using System.Collections.Immutable;
using Plus.Communication.Packets.Outgoing.Quests;
using Plus.HabboHotel.Quests;
using Plus.HabboHotel.Users;
using Xunit;

namespace Plus.Tests;

public sealed class QuestWireComposerTests
{
    [Fact]
    public void StartedComposerWritesExactPreparedFields()
    {
        QuestWireData data = new("social", 2, 7, 3, 42, true, "CHAT", "bit", 10, "talk", 4, 5, 6);
        var packet = new HabbiconTestSupport.RecordingPacket();

        new QuestStartedComposer(data).Compose(packet);

        Assert.Equal(new object[] { "social", 2, 7, 3, 42, true, "CHAT", "bit", 10, "talk", 4, 5, 6, "", "", true, false }, packet.Writes);
    }

    [Fact]
    public void CompletedComposerPreservesTrailingActivationFlag()
    {
        QuestWireData data = new("social", 2, 7, 3, 42, false, "CHAT", "bit", 10, "talk", 5, 5, 6);
        var packet = new HabbiconTestSupport.RecordingPacket();

        new QuestCompletedComposer(data).Compose(packet);

        Assert.Equal(18, packet.Writes.Count);
        Assert.Equal(true, packet.Writes[^1]);
    }

    [Fact]
    public void AbortedComposerWritesExpiredFlagThenQuestBlock()
    {
        QuestWireData data = new("social", 2, 7, 3, 42, false, "CHAT", "bit", 10, "talk", 4, 5, 6);
        var packet = new HabbiconTestSupport.RecordingPacket();

        new QuestAbortedComposer(data).Compose(packet);

        Assert.Equal(new object[] { false, "social", 2, 7, 3, 42, false, "CHAT", "bit", 10, "talk", 4, 5, 6, "", "", true, false }, packet.Writes);
    }

    [Fact]
    public void PreparedSnapshotRecomposesIdenticallyAfterSessionMutation()
    {
        var stats = new HabboStats(0, 0, 0, 0, 0, 0, 0, 42, 0, "");
        var habbo = new Habbo { Id = 7, HabboStats = stats, Quests = new() { [42] = 4 } };
        var (client, _) = HabbiconTestSupport.Client(habbo);
        var quest = new Quest(42, "social", 2, QuestType.SocialChat, 5, "talk", 10, "bit", 3);
        var composer = new QuestStartedComposer(QuestWireDataFactory.Create(client, quest, 7, null));
        var first = new HabbiconTestSupport.RecordingPacket();
        composer.Compose(first);

        habbo.HabboStats.QuestId = 0;
        habbo.Quests[42] = 99;
        var second = new HabbiconTestSupport.RecordingPacket();
        composer.Compose(second);

        Assert.Equal(first.Writes, second.Writes);
    }

    [Fact]
    public void ListComposerUsesFrozenOrderingAndCount()
    {
        var active = new QuestWireData("a", 0, 1, 3, 1, true, "A", "", 1, "a", 0, 1, 0);
        var dead = QuestWireDataFactory.Empty("b");
        var source = ImmutableArray.Create(active, dead);
        var packet = new HabbiconTestSupport.RecordingPacket();

        new QuestListComposer(new(true, source)).Compose(packet);

        Assert.Equal(2, packet.Writes[0]);
        Assert.Equal("a", packet.Writes[1]);
        Assert.Equal("b", packet.Writes[18]);
        Assert.Equal(true, packet.Writes[^1]);
    }

    [Fact]
    public void SeasonalQuestWritesItsChainCodeThenSecondsLeft()
    {
        QuestWireData data = new("dec26_games", 0, 25, -1, 2370, true, "CUSTOM_WIRED_ACTION", "", 1, "1795686837869", 0, 1, 1,
            "1795686706974", 2106826);
        var packet = new HabbiconTestSupport.RecordingPacket();

        new QuestStartedComposer(data).Compose(packet);

        Assert.Equal(new object[] { "dec26_games", 0, 25, -1, 2370, true, "CUSTOM_WIRED_ACTION", "", 1, "1795686837869", 0, 1, 1,
            "", "1795686706974", true, true, 2106826 }, packet.Writes);
    }

    [Fact]
    public void FactorySendsSortOrderChainCodeAndTimeLeftUntilTheQuestCloses()
    {
        var stats = new HabboStats(0, 0, 0, 0, 0, 0, 0, 2370, 0, "");
        var (client, _) = HabbiconTestSupport.Client(new Habbo { Id = 7, HabboStats = stats });
        var end = new DateTimeOffset(2026, 12, 31, 0, 0, 0, TimeSpan.Zero);
        var seasonal = new Quest(2370, "dec26_games", 1, QuestType.CustomWiredAction, 1, "1795686837869", 1, "", -1,
            new(new Plus.HabboHotel.Campaigns.CampaignId(2)), "1795686706974", 1);

        var started = QuestWireDataFactory.Create(client, seasonal, 25, end, now: end.AddSeconds(-2106826.6));

        Assert.Equal("CUSTOM_WIRED_ACTION", started.ActionName);
        Assert.Equal(1, started.SortOrder);
        Assert.Equal("1795686706974", started.ChainCode);
        Assert.Equal(2106826, started.SecondsLeft);
        Assert.Equal(0, QuestWireDataFactory.Create(client, seasonal, 25, end, now: end.AddSeconds(5)).SecondsLeft);

        var classic = new Quest(299, "battleball", 1, QuestType.ExploreFindItem, 1, "FINDBBCOUNTER", 0, "", -1, null, sortOrder: 7);
        var listed = QuestWireDataFactory.Create(client, classic, 22, null, now: end);

        Assert.Equal(7, listed.SortOrder);
        Assert.Equal(Quest.MainChain, listed.ChainCode);
        Assert.Null(listed.SecondsLeft);
    }

    [Fact]
    public void AQuestAloneInItsCategoryCountsFromZero()
    {
        var (client, _) = HabbiconTestSupport.Client(new Habbo { Id = 7, HabboStats = new HabboStats(0, 0, 0, 0, 0, 0, 0, 0, 0, "") });
        var fourthDay = new Quest(42, "season_4", 4, QuestType.SocialChat, 5, "talk", 10, "", 3);

        Assert.Equal(0, QuestWireDataFactory.Create(client, fourthDay, 1, null).CategoryProgress);
        Assert.Equal(1, QuestWireDataFactory.Create(client, fourthDay, 1, null, QuestWireKind.Completed).CategoryProgress);
        Assert.Equal(3, QuestWireDataFactory.Create(client, fourthDay, 7, null).CategoryProgress);
    }
}
