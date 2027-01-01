using System.Data;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Plus.Communication.Flash;
using Plus.Communication.Packets.Outgoing;
using Plus.HabboHotel.Campaigns;
using Plus.HabboHotel.Friends;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Groups;
using Plus.HabboHotel.Quests;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.UserData;
using Plus.Plugin;
using Xunit;

namespace Plus.Tests;

public sealed class QuestCampaignTests
{
    private const int Day = 86_400;
    private static readonly CampaignId XmasId = new(1);
    private static readonly CampaignId GamesId = new(2);
    private static readonly DateTimeOffset Start = new(2026, 12, 1, 6, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset End = new(2026, 12, 31, 23, 59, 59, TimeSpan.Zero);

    private static readonly Quest Social = new(5, "social", 1, QuestType.SocialChat, 1, "chat", 5, "", 0);
    private static readonly Quest Door1 = Daily(143, 1, null, Day);
    private static readonly Quest Door2 = Daily(144, 2, Day, 2 * Day);
    private static readonly Quest Door3 = Daily(145, 3, 2 * Day, 3 * Day);
    private static readonly Quest Games = new(182, "dec26_games", 1, QuestType.CustomWiredAction, 1, "1795686837869", 1, "", -1,
        new(GamesId), "1795686706974");
    private static readonly Quest GamesHunt = new(183, "dec26_games", 2, QuestType.CustomWiredAction, 2, "1795687392524", 1, "", -1,
        new(GamesId, Day), "1795686706974");
    private static readonly Quest Week1 = new(401, "weekly", 1, QuestType.SocialWave, 1, "week1", 0, "", 0, new(XmasId, null, 7 * Day));
    private static readonly Quest Week2 = new(402, "weekly", 2, QuestType.SocialWave, 1, "week2", 0, "", 0, new(XmasId, 7 * Day, 14 * Day));
    private static readonly Quest ChainFirst = new(411, "chain", 1, QuestType.CustomWiredAction, 1, "c1", 1, "", -1, new(GamesId), "chain");
    private static readonly Quest ChainMissed = new(412, "chain", 2, QuestType.CustomWiredAction, 1, "c2", 1, "", -1, new(GamesId, null, Day), "chain");
    private static readonly Quest ChainLast = new(413, "chain", 3, QuestType.CustomWiredAction, 1, "c3", 1, "", -1, new(GamesId), "chain");
    private static readonly Quest GamesFinal = new(184, "dec26_games", 3, QuestType.CustomWiredAction, 1, "1795687392525", 1, "", -1,
        new(GamesId), "1795686706974");

    [Fact]
    public void APermanentQuestIsAlwaysOpenAndNeverCloses()
    {
        Assert.True(Social.IsOpen(CampaignBook.Empty, Start));
        Assert.True(Social.IsOpen(CampaignBook.Empty, DateTimeOffset.MaxValue));
        Assert.Null(Social.ClosesAt(CampaignBook.Empty));
    }

    [Theory]
    [InlineData("live", true)]
    [InlineData("disabled", false)]
    [InlineData("upcoming", false)]
    [InlineData("ended", false)]
    [InlineData("missing", false)]
    public void ACampaignQuestIsOpenOnlyWhileItsCampaignIsLive(string status, bool open)
    {
        var at = Start.AddHours(1);
        CampaignWindow? window = status switch
        {
            "live" => new(true, Start, End),
            "disabled" => new(false, Start, End),
            "upcoming" => new(true, at.AddTicks(1), End),
            "ended" => new(true, Start, at),
            _ => null,
        };
        var book = window is { } live ? Book(Xmas(live)) : CampaignBook.Empty;

        Assert.Equal(open, Door1.IsOpen(book, at));
    }

    [Fact]
    public void ADayQuestOpensAtItsOffsetAndClosesAtItsOwnClose()
    {
        var book = Book(Xmas(new(true, Start, Start.AddDays(30))));

        Assert.False(Door2.IsOpen(book, Start.AddDays(1).AddTicks(-1)));
        Assert.True(Door2.IsOpen(book, Start.AddDays(1)));
        Assert.True(Door2.IsOpen(book, Start.AddDays(2).AddTicks(-1)));
        Assert.False(Door2.IsOpen(book, Start.AddDays(2)));
        Assert.Equal(Start.AddDays(2), Door2.ClosesAt(book));
        Assert.True(Door1.IsOpen(book, Start));
        Assert.Equal(Start.AddDays(1), Door1.ClosesAt(book));
    }

    [Fact]
    public void MovingTheCampaignStartMovesEveryDay()
    {
        var moved = Start.AddDays(3);
        var book = Book(Xmas(new(true, moved, moved.AddDays(30))));

        Assert.False(Door1.IsOpen(book, Start.AddHours(1)));
        Assert.True(Door1.IsOpen(book, moved));
        Assert.False(Door2.IsOpen(book, moved));
        Assert.True(Door2.IsOpen(book, moved.AddDays(1)));
        Assert.True(Door3.IsOpen(book, moved.AddDays(2)));
        Assert.Equal([moved.AddDays(1), moved.AddDays(2), moved.AddDays(3)], new[] { Door1, Door2, Door3 }.Select(door => door.ClosesAt(book)));
    }

    [Fact]
    public void ProlongingExtendsOnlyTheQuestsThatCloseWithTheCampaign()
    {
        var withOwnClose = Daily(146, 4, null, 2 * Day);
        var followsCampaign = Daily(147, 5, Day, null);
        var book = Book(Xmas(new(true, Start, Start.AddDays(10))));
        var prolonged = Book(Xmas(new(true, Start, Start.AddDays(17))));

        Assert.Equal(Start.AddDays(10), followsCampaign.ClosesAt(book));
        Assert.Equal(Start.AddDays(17), followsCampaign.ClosesAt(prolonged));
        Assert.Equal(Start.AddDays(2), withOwnClose.ClosesAt(book));
        Assert.Equal(Start.AddDays(2), withOwnClose.ClosesAt(prolonged));
        Assert.True(followsCampaign.IsOpen(prolonged, Start.AddDays(16)));
        Assert.False(withOwnClose.IsOpen(prolonged, Start.AddDays(16)));
    }

    [Fact]
    public void ACampaignThatEndsBeforeAQuestsOwnCloseClosesTheQuestWithIt()
    {
        var book = Book(Xmas(new(true, Start, Start.AddHours(12))));

        Assert.Equal(Start.AddHours(12), Door1.ClosesAt(book));
        Assert.True(Door1.IsOpen(book, Start.AddHours(12).AddTicks(-1)));
        Assert.False(Door1.IsOpen(book, Start.AddHours(12)));
    }

    [Fact]
    public void ACampaignWithoutAStartOpensAndClosesItsQuestsAtItsOwnBounds()
    {
        var book = Book(Xmas(new(true, null, End)));

        Assert.True(Door2.IsOpen(book, Start));
        Assert.Equal(End, Door2.ClosesAt(book));
        Assert.Null(Door1.ClosesAt(Book(Xmas(new(true, null, null)))));
    }

    [Fact]
    public void AQuestChangesOnlyInsideItsCampaign()
    {
        var never = Daily(150, 6, null, 0);
        var book = Book(Xmas(new(true, Start, Start.AddDays(1))));

        Assert.Null(Door2.NextChangeAfter(book, Start.AddHours(1)));
        Assert.Null(Door1.NextChangeAfter(book, Start.AddHours(1)));
        Assert.Null(never.NextChangeAfter(book, Start.AddDays(-1)));
        Assert.Equal(Start.AddDays(1), Door1.NextChangeAfter(Book(Xmas(new(true, Start, End))), Start.AddHours(1)));
    }

    [Fact]
    public void TheListShowsOnlyTheDoorsThatAreOpenThatDay()
    {
        var (manager, campaigns, clock, _) = Manager([Social, Door1, Door2, Door3], Xmas(new(true, Start, Start.AddDays(30))));
        var (client, sent) = Player(0);

        clock.SetUtcNow(Start.AddHours(12));
        manager.GetList(client, null);
        clock.SetUtcNow(Start.AddDays(1).AddHours(1));
        manager.GetList(client, null);
        campaigns.Book = Book(Xmas(new(false, Start, Start.AddDays(30))));
        manager.GetList(client, null);

        var lists = Lists(sent);
        Assert.Equal(["social", "xmas2012_1"], lists[0].Quests.Select(quest => quest.Category));
        Assert.Equal(["social", "xmas2012_2"], lists[1].Quests.Select(quest => quest.Category));
        Assert.Equal(["social"], lists[2].Quests.Select(quest => quest.Category));
    }

    [Fact]
    public void TheListSendsTheSecondsLeftOfEachQuestsOwnWindow()
    {
        var (manager, campaigns, clock, _) = Manager([Social, Games, Door1], Xmas(new(true, Start, Start.AddDays(30))),
            GamesCampaign(new(true, null, End)));
        var (client, sent) = Player(0);

        clock.SetUtcNow(Start.AddHours(1));
        manager.GetList(client, null);
        clock.SetUtcNow(End.AddSeconds(-1_000_000));
        manager.GetList(client, null);
        campaigns.Book = Book(Xmas(new(true, Start, Start.AddDays(30))), GamesCampaign(new(true, null, End.AddDays(7))));
        manager.GetList(client, null);

        var lists = Lists(sent);
        var before = lists[1].Quests.ToDictionary(quest => quest.Category);
        var prolonged = lists[2].Quests.ToDictionary(quest => quest.Category);
        Assert.Equal(Day - 3_600, lists[0].Quests.Single(quest => quest.Category == "xmas2012_1").SecondsLeft);
        Assert.Null(before["social"].SecondsLeft);
        Assert.Equal(1_000_000, before["dec26_games"].SecondsLeft);
        Assert.Equal(1_000_000 + 7 * Day, prolonged["dec26_games"].SecondsLeft);
        Assert.False(before.ContainsKey("xmas2012_1"));
    }

    [Fact]
    public void StartRefusesAQuestThatIsNotOpen()
    {
        var (manager, campaigns, clock, store) = Manager([Door2], Xmas(new(true, Start, Start.AddDays(30))));
        var service = new QuestProgressService(store, manager);
        var (early, earlySent) = Player(0);

        service.Start(early, Door2.Id);

        Assert.Empty(store.Started);
        Assert.Equal(0, early.GetHabbo().HabboStats!.QuestId);
        Assert.Empty(earlySent);

        clock.SetUtcNow(Start.AddDays(1));
        var (open, _) = Player(0);
        service.Start(open, Door2.Id);

        Assert.Equal([(7, Door2.Id)], store.Started);
        Assert.Equal(Door2.Id, open.GetHabbo().HabboStats!.QuestId);
    }

    [Fact]
    public void StartNextRefusesANextQuestThatIsNotOpen()
    {
        var first = new Quest(10, "games", 1, QuestType.SocialChat, 1, "chat", 1, "", 0, new(GamesId));
        var second = new Quest(11, "games", 2, QuestType.SocialChat, 1, "chat2", 1, "", 0, new(GamesId, Day));
        var (manager, _, _, store) = Manager([first, second], GamesCampaign(new(true, Start, End)));
        var (client, _) = Player(0);
        client.GetHabbo().QuestLastCompleted = first.Id;
        client.GetHabbo().CurrentRoom = (Plus.HabboHotel.Rooms.Room)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Plus.HabboHotel.Rooms.Room));

        new QuestProgressService(store, manager).StartNext(client);

        Assert.Empty(store.Started);
        Assert.Equal(0, client.GetHabbo().HabboStats!.QuestId);
    }

    [Fact]
    public void CompletingAChainQuestDoesNotStartANextQuestThatIsNotOpenYet()
    {
        var (manager, _, _, store) = Manager([Games, GamesHunt], GamesCampaign(new(true, Start, End)));
        var (client, _) = Player(Games.Id);

        manager.SetWiredProgress(client, Games, 1);

        Assert.Equal((7, Games.Id, 1, true), Assert.Single(store.Saved));
        Assert.Empty(store.Started);
        Assert.Equal(0, client.GetHabbo().HabboStats!.QuestId);
    }

    [Fact]
    public void CompletingAChainQuestWaitsForItsNextQuestInsteadOfSkippingAhead()
    {
        var (manager, _, _, store) = Manager([Games, GamesHunt, GamesFinal], GamesCampaign(new(true, Start, End)));
        var (client, _) = Player(Games.Id);

        manager.SetWiredProgress(client, Games, 1);

        Assert.Empty(store.Started);
        Assert.Equal(0, client.GetHabbo().HabboStats!.QuestId);
    }

    [Fact]
    public async Task DisablingACampaignClearsTheActiveQuestKeepsItsProgressAndRefreshesTheList()
    {
        var hotel = await Hotel([Social, Games], GamesCampaign(new(true, null, End)));
        var (client, sent) = hotel.Online(Games.Id, (Games.Id, 3));

        await hotel.Campaigns.Save(Schedule(hotel.Campaigns.Book, "dec26_games", new(false, null, End)), new CampaignActor.Rcon());

        Assert.Equal(0, client.GetHabbo().HabboStats!.QuestId);
        Assert.Equal(3, client.GetHabbo().GetQuestProgress(Games.Id));
        Assert.Empty(hotel.Store.Cancelled);
        var list = Assert.Single(Lists(sent));
        Assert.False(list.Send);
        Assert.Equal(["social"], list.Quests.Select(quest => quest.Category));
    }

    [Fact]
    public async Task ACampaignChangeLeavesAnOpenActiveQuestActive()
    {
        var hotel = await Hotel([Social, Games], GamesCampaign(new(true, null, End)));
        var (client, sent) = hotel.Online(Social.Id);

        await hotel.Campaigns.Save(Schedule(hotel.Campaigns.Book, "dec26_games", new(false, null, End)), new CampaignActor.Rcon());

        Assert.Equal(Social.Id, client.GetHabbo().HabboStats!.QuestId);
        Assert.True(Assert.Single(Lists(sent)).Quests.Single(quest => quest.Category == "social").Started);
    }

    [Fact]
    public async Task ReEnablingTheCampaignLetsThePlayerStartTheQuestAgainWithItsProgress()
    {
        var hotel = await Hotel([Games], GamesCampaign(new(true, null, End)));
        var (client, _) = hotel.Online(Games.Id, (Games.Id, 3));

        await hotel.Campaigns.Save(Schedule(hotel.Campaigns.Book, "dec26_games", new(false, null, End)), new CampaignActor.Rcon());
        await hotel.Campaigns.Save(Schedule(hotel.Campaigns.Book, "dec26_games", new(true, null, End)), new CampaignActor.Rcon());
        hotel.Store.StartProgress = 3;
        new QuestProgressService(hotel.Store, hotel.Quests).Start(client, Games.Id);

        Assert.Equal(Games.Id, client.GetHabbo().HabboStats!.QuestId);
        Assert.Equal(3, client.GetHabbo().GetQuestProgress(Games.Id));
    }

    [Fact]
    public async Task TheCampaignEndingOnItsOwnClearsTheActiveQuest()
    {
        var hotel = await Hotel([Games], GamesCampaign(new(true, null, Start.AddMinutes(1))));
        var (client, sent) = hotel.Online(Games.Id, (Games.Id, 1));

        hotel.Clock.Advance(TimeSpan.FromMinutes(1));
        await hotel.Campaigns.Reload();

        Assert.Equal(0, client.GetHabbo().HabboStats!.QuestId);
        Assert.Empty(Assert.Single(Lists(sent)).Quests);
    }

    [Fact]
    public async Task TheNextDayOpensForOnlinePlayersAtItsOffset()
    {
        var hotel = await Hotel([Door1, Door2], Xmas(new(true, Start, Start.AddDays(30))));
        var (client, sent) = hotel.Online(Door1.Id, (Door1.Id, 1));

        hotel.Clock.Advance(TimeSpan.FromDays(1));

        Assert.Equal(0, client.GetHabbo().HabboStats!.QuestId);
        Assert.Equal(1, client.GetHabbo().GetQuestProgress(Door1.Id));
        Assert.Equal(["xmas2012_2"], Assert.Single(Lists(sent)).Quests.Select(quest => quest.Category));
    }

    [Fact]
    public async Task QuestsWithoutTheirOwnOffsetsWakeNobody()
    {
        var hotel = await Hotel([Social, Games], GamesCampaign(new(true, null, End)));
        var (_, sent) = hotel.Online(Social.Id);

        hotel.Clock.Advance(TimeSpan.FromDays(2));

        Assert.Empty(Lists(sent));
    }

    [Fact]
    public async Task OneFailingPlayerDoesNotStopThePushForOthersOrLaterDays()
    {
        var hotel = await Hotel([Door1, Door2, Door3], Xmas(new(true, Start, Start.AddDays(30))));
        hotel.Clients.Add(BrokenPlayer().Client);
        var (_, sent) = hotel.Online(0);

        hotel.Clock.Advance(TimeSpan.FromDays(1));
        hotel.Clock.Advance(TimeSpan.FromDays(1));

        Assert.Equal(["xmas2012_2", "xmas2012_3"], Lists(sent).Select(list => list.Quests.Single().Category));
    }

    [Fact]
    public async Task MovingTheCampaignStartArmsTheNextDayAgain()
    {
        var hotel = await Hotel([Door1, Door2], Xmas(new(true, Start, Start.AddDays(30))));
        var (_, sent) = hotel.Online(0);

        await hotel.Campaigns.Save(Schedule(hotel.Campaigns.Book, "xmas2012", new(true, Start.AddHours(12), Start.AddDays(30))), new CampaignActor.Rcon());
        hotel.Clock.Advance(TimeSpan.FromDays(1));
        var beforeTheNewOffset = Lists(sent).Count;
        hotel.Clock.Advance(TimeSpan.FromHours(12));

        // One list for the edit and one when the moved start opens day 1; day 2 waits for its own moved offset.
        Assert.Equal(2, beforeTheNewOffset);
        Assert.Equal(3, Lists(sent).Count);
        Assert.Equal(["xmas2012_2"], Lists(sent).Last().Quests.Select(quest => quest.Category));
    }

    [Fact]
    public void AnArmThatReadAnOldCampaignBookDoesNotOverwriteANewerOne()
    {
        var clock = new FakeTimeProvider(Start.AddHours(1));
        var campaigns = new GatedCampaigns(Book(Xmas(new(false, Start, Start.AddDays(30)))));
        var clients = new List<GameClient>();
        var manager = new QuestManager(null!, CatalogSnapshotTestSupport.Proxy<IMessengerDataLoader>((_, _) => null), NullLogger<QuestManager>.Instance,
            new RecordingStore(), campaigns, clock, DailyTaskTests.ClientList.Create(clients));
        manager.Swap([Door1, Door2]);
        var (client, sent) = Player(0);
        clients.Add(client);
        var reload = new Thread(() => manager.Swap([Door1, Door2]));
        campaigns.BlockThread = reload.ManagedThreadId;
        reload.Start();
        Assert.True(campaigns.Reached.Wait(TimeSpan.FromSeconds(5)));

        campaigns.Book = Book(Xmas(new(true, Start, Start.AddDays(30))));
        var release = Task.Run(async () => { await Task.Delay(200); campaigns.Release.Set(); });
        manager.RefreshAll();
        reload.Join();
        release.Wait();
        var before = Lists(sent).Count;
        clock.Advance(TimeSpan.FromDays(1));

        Assert.Equal(before + 1, Lists(sent).Count);
    }

    [Fact]
    public async Task ClearingAnExpiredActiveQuestSendsAnExpiredCancelBeforeTheList()
    {
        var hotel = await Hotel([Social, Games], GamesCampaign(new(true, null, End)));
        var (_, sent) = hotel.Online(Games.Id, (Games.Id, 3));

        await hotel.Campaigns.Save(Schedule(hotel.Campaigns.Book, "dec26_games", new(false, null, End)), new CampaignActor.Rcon());

        Assert.Equal([ServerPacketHeader.QuestAbortedComposer, ServerPacketHeader.QuestListComposer],
            sent.Select(packet => packet.Header).Where(header => header is ServerPacketHeader.QuestAbortedComposer or ServerPacketHeader.QuestListComposer));
        Assert.Equal(1, sent.Single(packet => packet.Header == ServerPacketHeader.QuestAbortedComposer).Payload[0]);
        Assert.Empty(hotel.Store.Cancelled);
    }

    [Fact]
    public void ACategoryWithSeveralWindowsOffersTheOpenWeekAfterAMissedOne()
    {
        var (manager, _, clock, _) = Manager([Week1, Week2], Xmas(new(true, Start, Start.AddDays(30))));
        var (client, sent) = Player(0);

        clock.SetUtcNow(Start.AddDays(1));
        manager.GetList(client, null);
        clock.SetUtcNow(Start.AddDays(8));
        manager.GetList(client, null);

        Assert.Equal([Week1.Id, Week2.Id], Lists(sent).Select(list => list.Quests.Single().Id));
    }

    [Fact]
    public void ACompletedWeekWaitsForTheNextWeekAsAnEmptyEntry()
    {
        var (manager, _, clock, _) = Manager([Week1, Week2], Xmas(new(true, Start, Start.AddDays(30))));
        var (client, sent) = Player(0, (Week1.Id, 1));

        clock.SetUtcNow(Start.AddDays(1));
        manager.GetList(client, null);

        var quest = Assert.Single(Assert.Single(Lists(sent)).Quests);
        Assert.Equal(("weekly", 0), (quest.Category, quest.Id));
    }

    [Fact]
    public void AChainSkipsANextQuestWhoseWindowHasEnded()
    {
        var (manager, _, clock, store) = Manager([ChainFirst, ChainMissed, ChainLast], GamesCampaign(new(true, Start, End)));
        var (client, _) = Player(ChainFirst.Id);
        clock.SetUtcNow(Start.AddDays(2));

        manager.SetWiredProgress(client, ChainFirst, 1);

        Assert.Equal([(7, ChainLast.Id)], store.Started);
        Assert.Equal(ChainLast.Id, client.GetHabbo().HabboStats!.QuestId);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AQuestThatClosesWhenItOpensNeverOpens(bool campaignHasAStart)
    {
        var book = Book(Xmas(new(true, campaignHasAStart ? Start : null, null)));

        Assert.False(Daily(160, 11, null, 0).IsOpen(book, Start.AddDays(5)));
        Assert.False(Daily(149, 7, 6 * Day, 6 * Day).IsOpen(book, Start.AddDays(6)));
    }

    [Fact]
    public void TryClearQuestClearsOnlyTheGivenQuest()
    {
        var stats = new HabboStats(0, 0, 0, 0, 0, 0, 0, Games.Id, 0, "");

        Assert.False(stats.TryClearQuest(Social.Id));
        Assert.Equal(Games.Id, stats.QuestId);
        Assert.True(stats.TryClearQuest(Games.Id));
        Assert.Equal(0, stats.QuestId);
    }

    [Fact]
    public async Task AChangeToACampaignWithoutQuestsSendsNothing()
    {
        var track = new Campaign(new CampaignId(3), Code("introduction"), "Introduction", Campaign.HotelOwner, new(true, null, null), CampaignPromo.None,
            CampaignContent.RewardTrack, 1, null, Start);
        var hotel = await Hotel([Games], GamesCampaign(new(true, null, End)), track);
        var (client, sent) = hotel.Online(Games.Id);

        await hotel.Campaigns.Save(Schedule(hotel.Campaigns.Book, "introduction", new(false, null, null)), new CampaignActor.Rcon());

        Assert.Empty(sent);
        Assert.Equal(Games.Id, client.GetHabbo().HabboStats!.QuestId);
    }

    [Theory]
    [InlineData(true, 182)]
    [InlineData(false, 0)]
    public async Task LoginKeepsAnActiveQuestOnlyWhileItIsOpen(bool live, int expected)
    {
        var (manager, _, _, _) = Manager([Games], GamesCampaign(new(live, null, End)));
        var stats = new HabboStats(0, 0, 0, 0, 0, 0, 0, Games.Id, 0, "01/02");
        var habbo = new Habbo { Id = 7, Quests = new() { [Games.Id] = 3 } };
        var statistics = CatalogSnapshotTestSupport.Proxy<IHabboStatsService>((method, _) => method == "LoadHabboStats" ? Task.FromResult(stats) : Task.CompletedTask);

        await new LoadStatisticsLoginTask(statistics, CatalogSnapshotTestSupport.Proxy<IGroupManager>((_, _) => false), new FakeTimeProvider(Start),
            TestLogging.For<LoadStatisticsLoginTask>(), manager).Load(habbo);

        Assert.Equal(expected, habbo.HabboStats!.QuestId);
        Assert.Equal(3, habbo.GetQuestProgress(Games.Id));
    }

    [Fact]
    public void TheProductionScanBuildsCampaignsWithTheQuestListener()
    {
        var services = new ServiceCollection();
        services.AddSingleton(EditorTestSupport.UntouchableDatabase());
        services.AddSingleton(CatalogSnapshotTestSupport.Proxy<Plus.Core.Settings.ISettingsManager>((_, _) => null));
        services.AddSingleton(CatalogSnapshotTestSupport.Proxy<IMessengerDataLoader>((_, _) => null));
        services.AddSingleton<IGameClientManager>(DailyTaskTests.ClientList.Create([]));
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(typeof(Microsoft.Extensions.Logging.ILogger<>), typeof(NullLogger<>));
        var gameAssembly = typeof(QuestManager).Assembly;
        Plus.Program.AddAssignableTo<Plus.Core.IStartable>(services, gameAssembly);
        Plus.Program.AddAssignableTo<Plus.HabboHotel.Quests.DailyTasks.IDailyTaskStore>(services, gameAssembly);
        Plus.Program.AddAssignableTo<ICampaignStore>(services, gameAssembly);
        Plus.Program.AddAssignableTo<ICampaignListener>(services, gameAssembly);
        Plus.Program.AddAssignableTo<IQuestProgressStore>(services, gameAssembly);
        services.AddSingleton(CatalogSnapshotTestSupport.Proxy<Plus.HabboHotel.CommunityGoals.ICommunityGoals>((_, _) => null));
        using var provider = services.BuildServiceProvider();

        var campaigns = provider.GetRequiredService<ICampaigns>();
        var quests = provider.GetRequiredService<IQuestManager>();

        Assert.Same(quests, provider.GetRequiredService<QuestManager>());
        Assert.Contains(provider.GetServices<ICampaignListener>(), listener => listener is QuestCampaignListener);
        Assert.NotNull(campaigns.Book);
    }

    private static Quest Daily(int id, int day, int? opens, int? closes) =>
        new(id, "xmas2012_" + day, day, QuestType.SocialWave, 1, "door" + day, 0, "", 0, new(XmasId, opens, closes));

    private static Campaign Xmas(CampaignWindow window) =>
        new(XmasId, Code("xmas2012"), "xmas2012", Campaign.HotelOwner, window, CampaignPromo.None, CampaignContent.Quests, 1, null, Start);

    private static Campaign GamesCampaign(CampaignWindow window) =>
        new(GamesId, Code("dec26_games"), "dec26_games", Campaign.HotelOwner, window, CampaignPromo.None, CampaignContent.Quests, 1, null, Start);

    private static CampaignBook Book(params Campaign[] campaigns) => new(campaigns);

    private static CampaignCode Code(string text) => CampaignCode.TryParse(text, out var code) ? code : throw new ArgumentException(text);

    private static CampaignScheduleEdit Schedule(CampaignBook book, string code, CampaignWindow window)
    {
        var campaign = book.Find(Code(code))!;

        return new(campaign.Code, campaign.Revision, campaign.Name, window, campaign.Promo);
    }

    private static (QuestManager Manager, FixedCampaigns Campaigns, FakeTimeProvider Clock, RecordingStore Store) Manager(Quest[] quests, params Campaign[] campaigns)
    {
        var clock = new FakeTimeProvider(Start);
        var schedule = new FixedCampaigns(campaigns);
        var store = new RecordingStore();
        var manager = new QuestManager(null!, CatalogSnapshotTestSupport.Proxy<IMessengerDataLoader>((_, _) => null), NullLogger<QuestManager>.Instance, store,
            schedule, clock, DailyTaskTests.ClientList.Create([]));
        manager.Swap(quests);

        return (manager, schedule, clock, store);
    }

    private static (GameClient Client, List<(uint Header, byte[] Payload)> Sent) Player(int activeQuest, params (int Quest, int Progress)[] progress)
    {
        var stats = new HabboStats(0, 0, 0, 0, 0, 0, 0, activeQuest, 0, "");
        var habbo = new Habbo { Id = 7, HabboStats = stats, Quests = new(progress.ToDictionary(pair => pair.Quest, pair => pair.Progress)) };

        return HabbiconTestSupport.Client(habbo);
    }

    private static async Task<QuestHotel> Hotel(Quest[] quests, params Campaign[] campaigns)
    {
        var clock = new FakeTimeProvider(Start);
        var clients = new List<GameClient>();
        QuestManager? manager = null;
        var services = new ServiceCollection();
        services.AddSingleton<IGameClientManager>(DailyTaskTests.ClientList.Create(clients));
        services.AddSingleton(_ => manager!);
        var schedule = new Plus.HabboHotel.Campaigns.Campaigns(new MemoryCampaignStore(campaigns), [new QuestCampaignListener(services.BuildServiceProvider())], clock,
            NullLogger<Plus.HabboHotel.Campaigns.Campaigns>.Instance);
        var store = new RecordingStore();
        manager = new QuestManager(null!, CatalogSnapshotTestSupport.Proxy<IMessengerDataLoader>((_, _) => null), NullLogger<QuestManager>.Instance, store,
            schedule, clock, DailyTaskTests.ClientList.Create(clients));
        await schedule.Start();
        manager.Swap(quests);

        return new(schedule, manager, store, clients, clock);
    }

    private sealed record QuestHotel(Plus.HabboHotel.Campaigns.Campaigns Campaigns, QuestManager Quests, RecordingStore Store, List<GameClient> Clients, FakeTimeProvider Clock)
    {
        public (GameClient Client, List<(uint Header, byte[] Payload)> Sent) Online(int activeQuest, params (int Quest, int Progress)[] progress)
        {
            var player = Player(activeQuest, progress);
            Clients.Add(player.Client);

            return player;
        }
    }

    private sealed record ListedQuest(string Category, int Id, bool Started, int? SecondsLeft);

    private sealed record QuestList(bool Send, ListedQuest[] Quests);

    private static List<QuestList> Lists(List<(uint Header, byte[] Payload)> sent) =>
        [.. sent.Where(packet => packet.Header == ServerPacketHeader.QuestListComposer).Select(packet =>
        {
            var reader = new FlashIncomingPacket { Buffer = packet.Payload };
            var quests = new ListedQuest[reader.ReadInt()];

            for (var i = 0; i < quests.Length; i++) {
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
                reader.ReadInt();
                reader.ReadInt();
                reader.ReadInt();
                reader.ReadString();
                reader.ReadString();
                reader.ReadBool();
                int? secondsLeft = reader.ReadBool() ? reader.ReadInt() : null;
                quests[i] = new(category, id, started, secondsLeft);
            }

            return new QuestList(reader.ReadBool(), quests);
        })];

    private sealed class MemoryCampaignStore(IEnumerable<Campaign> rows) : ICampaignStore
    {
        private readonly Dictionary<CampaignCode, Campaign> _rows = rows.ToDictionary(row => row.Code);

        public Task<IReadOnlyList<Campaign>> LoadAll() => Task.FromResult<IReadOnlyList<Campaign>>(_rows.Values.OrderBy(row => row.Id.Value).ToArray());

        public Task<CampaignEditResult> Change(CampaignCode code, int revision, CampaignAudit audit, CampaignScheduleEdit? schedule,
            Func<Campaign, CampaignTransaction, Task<ContentWriteOutcome>>? content)
        {
            var changed = _rows[code] with { Revision = revision + 1, Window = schedule?.Window ?? _rows[code].Window };
            _rows[code] = changed;

            return Task.FromResult(new CampaignEditResult(CampaignEditError.None, changed));
        }

        public bool LockLive(CampaignId id, DateTimeOffset now, IDbConnection connection, IDbTransaction transaction) => throw new NotSupportedException();
        public Task<CampaignEditResult> Create(CampaignScheduleEdit edit, string owner, CampaignAudit audit) => throw new NotSupportedException();
        public Task<CampaignEditResult> Delete(CampaignCode code, int revision, CampaignAudit audit, Func<Campaign, bool> mayDelete) => throw new NotSupportedException();
    }

    // A player whose quest data throws, standing in for any failure of one session.
    private static (GameClient Client, List<(uint Header, byte[] Payload)> Sent) BrokenPlayer() =>
        HabbiconTestSupport.Client(new Habbo { Id = 8, HabboStats = new HabboStats(0, 0, 0, 0, 0, 0, 0, 0, 0, ""), Quests = null! });

    // Holds one thread inside its read of the book, so a test can land a newer book meanwhile.
    private sealed class GatedCampaigns(CampaignBook book) : ICampaigns
    {
        private CampaignBook _book = book;
        public int? BlockThread;
        public readonly ManualResetEventSlim Reached = new(false);
        public readonly ManualResetEventSlim Release = new(false);

        public CampaignBook Book
        {
            get
            {
                var snapshot = Volatile.Read(ref _book);

                if (BlockThread == Environment.CurrentManagedThreadId) {
                    BlockThread = null;
                    Reached.Set();
                    Release.Wait();
                }

                return snapshot;
            }
            set => Volatile.Write(ref _book, value);
        }

        public bool LockLive(CampaignId? id, DateTimeOffset now, IDbConnection connection, IDbTransaction transaction) => throw new NotSupportedException();
        public Task<CampaignEditResult> Save(CampaignScheduleEdit edit, CampaignActor actor) => throw new NotSupportedException();
        public Task<CampaignEditResult> Delete(CampaignCode code, int revision, CampaignActor actor) => throw new NotSupportedException();
        public Task<CampaignEditResult> EditContent(CampaignCode code, int revision, CampaignActor actor, CampaignContent kind,
            Func<Campaign, CampaignTransaction, Task<ContentWriteOutcome>> write) => throw new NotSupportedException();
        public Task<CampaignEditResult> Ensure(CampaignCode code, string name, CampaignWindow window, string owner) => throw new NotSupportedException();
        public Task Reload() => throw new NotSupportedException();
    }

    private sealed class RecordingStore : IQuestProgressStore
    {
        public int StartProgress { get; set; }
        public List<(int UserId, int QuestId)> Started { get; } = [];
        public List<(int UserId, int QuestId, int Progress, bool Completed)> Saved { get; } = [];
        public List<int> Cancelled { get; } = [];

        public bool TryStart(int userId, Quest quest, out int progress)
        {
            Started.Add((userId, quest.Id));
            progress = StartProgress;

            return true;
        }

        public void Cancel(int userId, Quest quest) => Cancelled.Add(quest.Id);

        public bool SaveProgress(Habbo user, Quest quest, int progress, bool completed)
        {
            Saved.Add((user.Id, quest.Id, progress, completed));

            return true;
        }
    }
}
