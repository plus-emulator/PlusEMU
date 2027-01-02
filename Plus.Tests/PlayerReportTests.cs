using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using Dapper;
using Microsoft.Extensions.Time.Testing;
using Plus.Communication.Packets;
using Plus.Communication.Packets.Incoming.Help;
using Plus.Communication.Packets.Incoming.Moderation;
using Plus.Communication.Packets.Outgoing;
using Plus.Communication.Packets.Outgoing.Help;
using Plus.Communication.Packets.Outgoing.Moderation;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.DataFormat;
using Plus.HabboHotel.Moderation;
using Plus.HabboHotel.Moderation.Reports;
using Plus.HabboHotel.Moderation.Sanctions;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.Inventory.Furniture;
using Xunit;
using static Plus.Tests.PlayerSanctionTests;

namespace Plus.Tests;

public sealed class PlayerReportTests
{
    private static readonly DateTimeOffset Now = new(2042, 2, 3, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void TheReporterHearsThatTheReportArrivedAndItIsKept()
    {
        var world = new World();
        world.Tickets.Submit(world.Reporter, new("He scams", 9, 2, 0, ["line"]));
        Assert.Equal([ServerPacketHeader.CallForHelpResultComposer], world.Heard());
        var report = Assert.Single(world.Store.Added);
        Assert.Equal((3, 1, 9, 2, "Player2", "He scams"), (report.UserId, report.Source, report.TopicId, report.ReportedId, report.ReportedName, report.Message));
        Assert.Equal(["line"], report.Evidence.AsEnumerable());
    }

    [Fact]
    public void AForwardedCaseIsKeptAsAReportOfItsSender()
    {
        var world = new World();
        world.Tickets.Forward(new(world.Reporter.GetHabbo(), 2, "Player2", 9, " Bullying ", 0, ["line"]));
        var report = Assert.Single(world.Store.Added);
        Assert.Equal((3, 1, 9, 2, "Player2", "Bullying"), (report.UserId, report.Source, report.TopicId, report.ReportedId, report.ReportedName, report.Message));
        world.Tickets.Pick(world.Staff, 1);
        world.Tickets.Close(world.Staff, 1, SupportTicketResult.Resolved);
        Assert.Equal(["decide 1 True"], world.Store.Done);
    }

    [Fact]
    public void AMutedPlayerCanReportUnlessTheHotelRefusesIt()
    {
        var world = new World(new() { ["moderation.info_url"] = "https://example.com/rules", ["moderation.report.muted_players"] = "0" });
        world.Reporter.GetHabbo().TimeMuted = 60;
        world.Tickets.Submit(world.Reporter, new("He scams", 9, 2, 0, []));
        Assert.Equal(Payload(new CallForHelpDisabledNotifyComposer("https://example.com/rules")), Assert.Single(world.ReporterSent).Payload);
        Assert.Empty(world.Open);

        var open = new World(new() { ["moderation.report.muted_players"] = "1" });
        open.Reporter.GetHabbo().TimeMuted = 60;
        open.Tickets.Submit(open.Reporter, new("He scams", 9, 2, 0, []));
        Assert.Single(open.Open);
    }

    [Theory]
    [InlineData(SupportTicketResult.Resolved, true)]
    [InlineData(SupportTicketResult.Useless, false)]
    public void TheDecisionOfStaffIsKept(SupportTicketResult result, bool sanctioned)
    {
        var world = new World();
        world.Tickets.Submit(world.Reporter, new("He scams", 9, 2, 0, []));
        world.Tickets.Pick(world.Staff, 1);
        world.Tickets.Close(world.Staff, 1, result);
        Assert.Equal([$"decide 1 {sanctioned}"], world.Store.Done);
        Assert.Contains(ServerPacketHeader.ModeratorSupportTicketResponseComposer, world.Heard());
    }

    [Fact]
    public void AWithdrawnReportIsConfirmedAndForgotten()
    {
        var world = new World();
        world.Tickets.Submit(world.Reporter, new("He scams", 9, 2, 0, []));
        world.ReporterSent.Clear();
        world.Tickets.DeletePending(world.Reporter);
        Assert.Equal([ServerPacketHeader.CallForHelpPendingCallsDeletedComposer], world.Heard());
        Assert.Equal(["remove 1"], world.Store.Done);
    }

    [Fact]
    public async Task OnlyTheSenderOfAReportInHandGetsAReply()
    {
        var world = new World();
        world.Tickets.Submit(world.Reporter, new("He scams", 9, 2, 0, []));
        world.ReporterSent.Clear();
        Assert.False(world.Tickets.Reply(world.Staff, 1, 3, "We look at it"));
        world.Tickets.Pick(world.Staff, 1);
        var message = new ModerationMsgEvent(world.Actions, world.Tickets);
        await message.Parse(world.Staff, HabbiconTestSupport.Incoming(3, "We look at it", "", "", -999, 1));
        Assert.Equal([ServerPacketHeader.CallForHelpReplyComposer], world.Heard());
        await message.Parse(world.Staff, HabbiconTestSupport.Incoming(2, "Hello", "", "", -999, 1));
        await message.Parse(world.Staff, HabbiconTestSupport.Incoming(3, "Hi"));
        Assert.Equal(["Message 2 Hello", "Message 3 Hi"], world.Done);
    }

    [Fact]
    public async Task APrivateChatIsReportedWithItsLines()
    {
        var world = new World();
        await new CallForHelpFromIMEvent(world.Tickets).Parse(world.Reporter, HabbiconTestSupport.Incoming("Bad words", 12, 2, 2, 2, "first", 3, "second", "", ""));
        var ticket = Assert.Single(world.Open);
        Assert.Equal((ReportSource.InstantMessage, 12, 2), ((ReportSource)ticket.Type, ticket.Category, ticket.Reported!.Id));
        Assert.Equal(["first", "second"], ticket.ReportedChats);
    }

    [Fact]
    public async Task APhotoReportTakesTheMakerFromThePhotoInTheRoom()
    {
        var world = new World();
        world.Hang(55, InteractionType.CameraPicture, """{"w":"photos/a.png","t":1,"o":"Player2","oi":2,"s":9}""");
        world.Hang(56, InteractionType.Postit, "note");
        var photo = new CallForHelpFromPhotoEvent(world.Tickets);
        await photo.Parse(world.Reporter, HabbiconTestSupport.Incoming("{}", 41, 9, 12, 55, "", ""));
        await photo.Parse(world.Reporter, HabbiconTestSupport.Incoming("{}", 42, 9, 12, 56, "", ""));
        await photo.Parse(world.Reporter, HabbiconTestSupport.Incoming("{}", 42, 9, 12, 57, "", ""));
        Assert.Empty(world.Open);
        await photo.Parse(world.Reporter, HabbiconTestSupport.Incoming("{}", 42, 9, 12, 55, "", ""));
        var ticket = Assert.Single(world.Open);
        Assert.Equal((ReportSource.Photo, 12, 2, 42u), ((ReportSource)ticket.Type, ticket.Category, ticket.Reported!.Id, ticket.Room!.Id));
        Assert.Contains("photos/a.png", ticket.Issue);
    }

    [Fact]
    public async Task ASelfieReportKeepsTheText()
    {
        var world = new World();
        world.Hang(55, InteractionType.CameraPicture, """{"w":"photos/a.png","o":"Player2","oi":2}""");
        await new CallForHelpFromSelfieEvent(world.Tickets).Parse(world.Reporter, HabbiconTestSupport.Incoming("{}", 42, 9, "Please look at this", 55));
        var ticket = Assert.Single(world.Open);
        Assert.Equal((int)ReportSource.Selfie, ticket.Type);
        Assert.StartsWith("Please look at this", ticket.Issue);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ADefaultActionClosesTheReportsAboutThePlayerOnlyWhenItWasGiven(bool given)
    {
        var world = new World { GivesNext = given };
        world.Tickets.Submit(world.Reporter, new("He scams", 9, 2, 0, []));
        world.Tickets.Pick(world.Staff, 1);
        await new CloseIssueDefaultActionEvent(world.Tickets).Parse(world.Staff, HabbiconTestSupport.Incoming(1, 1, 7, 9));
        Assert.Equal(["GiveNext 2 9 "], world.Done);
        Assert.Equal(given ? 0 : 1, world.Open.Count);
    }

    [Fact]
    public async Task ADefaultActionNeedsTheReportInHand()
    {
        var world = new World();
        world.Tickets.Submit(world.Reporter, new("He scams", 9, 2, 0, []));
        await world.Tickets.CloseWithNextSanction(world.Staff, 1, [], 9);
        Assert.Empty(world.Done);
    }

    [Fact]
    public async Task MyReportsListsTheReportsOfThePlayer()
    {
        var world = new World();
        PlayerReport report = new(1, "He scams", 9, "Player2", Now, null, false, null, null, false);
        world.Store.Rows = [report];
        await new GetMyReportStatusEvent(world.Tickets).Parse(world.Reporter, HabbiconTestSupport.Incoming());
        Assert.Equal(Payload(new MyReportStatusComposer([report])), Assert.Single(world.ReporterSent).Payload);
    }

    [Fact]
    public async Task OpenReportsAndAppealsComeBackAfterARestart()
    {
        var world = new World();
        world.Store.Waiting = [new(9, "Reporter", new(3, 1, 9, 2, "Player2", 42, "He scams", ["line"], Now), false),
            new(10, "Reporter", new(3, 7, 12, 0, "", 42, "Bad room", [], Now), true)];
        await world.Tickets.Start();
        world.Tickets.Pick(world.Staff, 1);
        world.Tickets.Close(world.Staff, 1, SupportTicketResult.Resolved);
        world.Tickets.Pick(world.Staff, 2);
        world.Tickets.Close(world.Staff, 2, SupportTicketResult.Resolved);
        Assert.Equal(["decide 9 True", "appeal 10 True"], world.Store.Done);
        Assert.Equal(2, world.Heard().Length);
    }

    [Fact]
    public async Task AnAppealGivesTheReportToStaffAgain()
    {
        var world = new World();
        await new AppealReportEvent(world.Tickets).Parse(world.Reporter, HabbiconTestSupport.Incoming(9));
        Assert.Empty(world.Open);
        world.Store.Appealable = new(3, 1, 12, 2, "Player2", 0, "He scams", ["line"], Now);
        world.Tickets.Appeal(world.Reporter, 9);
        Assert.Equal(Now.AddDays(-180), world.Store.DecidedAfter);
        var ticket = Assert.Single(world.Open);
        Assert.Equal((12, 2, "He scams"), (ticket.Category, ticket.Reported!.Id, ticket.Issue));

        // The appeal does not stand in the way of a new report, and the player cannot withdraw it.
        world.Tickets.DeletePending(world.Reporter);
        world.Tickets.Submit(world.Reporter, new("Again", 9, 2, 0, []));
        Assert.Equal(2, world.Open.Count);
        world.Tickets.Pick(world.Staff, ticket.Id);
        world.Tickets.Close(world.Staff, ticket.Id, SupportTicketResult.Useless);
        Assert.Equal(["appeal 9 False"], world.Store.Done);
    }

    [Fact]
    public void MyReportsKeepsTheOfficialFieldOrder()
    {
        var packet = new HabbiconTestSupport.RecordingPacket();
        var sent = DateTimeOffset.FromUnixTimeMilliseconds(5);
        new MyReportStatusComposer([new(7, "text", 9, "Name", sent, sent, false, sent, null, true)]).Compose(packet);
        Assert.Equal([1, 0, 7, 0, 5, "text", 9, "Name", 0, 5, true, false, (byte)1, 0, 5, -1, -1], packet.Writes);
    }

    [FoundationRuntimeDatabaseFact]
    public Task AReportIsKeptAndCanBeAppealedOnce() => FoundationRuntimeDatabase.Run((database, connection) =>
    {
        connection.Execute("INSERT INTO users (id, username) VALUES (7, 'One'), (8, 'Two')");
        connection.Execute(File.ReadAllText(HabbiconPacketTests.Repo("Database/Migrations/229_ReportsAndSanctions.sql")));
        var store = new PlayerReportStore(database);
        NewPlayerReport report = new(7, 1, 9, 8, "Two", 5, "He scams", ["a", "b"], Now);
        var id = store.Add(report);
        Assert.Null(store.Appeal(7, id, Now.AddDays(-1), Now));
        store.Decide(id, false, Now.AddHours(1));
        Assert.Null(store.Appeal(8, id, Now.AddDays(-1), Now));
        Assert.Null(store.Appeal(7, id, Now.AddHours(2), Now));
        var appeal = store.Appeal(7, id, Now.AddDays(-1), Now.AddHours(2))!;
        Assert.Equal(report.Evidence.AsEnumerable(), appeal.Evidence.AsEnumerable());
        Assert.Equal(report with { Evidence = appeal.Evidence }, appeal);
        Assert.Null(store.Appeal(7, id, Now.AddDays(-1), Now.AddHours(2)));
        Assert.Equal(AppealState.Waiting, Assert.Single(store.Of(7, 10)).Appeal);
        store.DecideAppeal(id, true, Now.AddHours(3));
        Assert.Equal(new PlayerReport(id, "He scams", 9, "Two", Now, Now.AddHours(1), false, Now.AddHours(2), Now.AddHours(3), true), Assert.Single(store.Of(7, 10)));
        var sanctioned = store.Add(report);
        var waiting = Assert.Single(store.Open());
        Assert.Equal((sanctioned, "One", 8, false), (waiting.Id, waiting.SenderName, waiting.Report.ReportedId, waiting.IsAppeal));
        store.Decide(sanctioned, true, Now);
        Assert.Null(store.Appeal(7, sanctioned, Now.AddDays(-1), Now));
        store.Remove(sanctioned);
        Assert.Equal(2, store.Of(7, 10).Count);
        store.Remove(store.Add(report));
        Assert.Equal(2, store.Of(7, 10).Count);

        return Task.CompletedTask;
    });

    private sealed class World
    {
        public readonly Memory Store = new();
        public readonly List<string> Done = [];
        public readonly List<ModerationTicket> Open = [];
        public readonly GameClient Reporter, Staff;
        public readonly List<(uint Header, byte[] Payload)> ReporterSent;
        public readonly IModeratorActionService Actions;
        public readonly ModeratorTicketService Tickets;
        private readonly Room _room = (Room)RuntimeHelpers.GetUninitializedObject(typeof(Room));
        private readonly RoomItemHandling _items;
        private int _lastId;
        public bool GivesNext { get; init; } = true;

        public World(Dictionary<string, string>? settings = null)
        {
            _room.Id = 42;
            _items = new(_room, TestRoomItemStore.Instance, TestRoomItemMetadataStore.Instance, TestGameClientManager.Empty, TestLanguageManager.RoomItems,
                TestItemRuntime.Interactors, TestItemRuntime.Travel, TestItemRuntime.Rewards);
            typeof(Room).GetField("_roomItemHandling", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(_room, _items);
            (Reporter, ReporterSent) = HabbiconTestSupport.Client(new Habbo { Id = 3, Username = "Reporter", CurrentRoom = _room });
            (Staff, _) = HabbiconTestSupport.Client(new Habbo { Id = 1, Username = "Staff", Access = EditorTestSupport.Access([PermissionKeys.ModerationTool, PermissionKeys.ModerationAlert], 90) });
            Actions = Fake<IModeratorActionService>((method, args) => Note(method, args[1..]));
            Tickets = new(
                Fake<IModerationManager>((method, args) => method switch
                {
                    "TryAddTicket" => Take((ModerationTicket)args[0]!),
                    "TryGetTicket" => (args[1] = Open.Find(ticket => ticket.Id == (int)args[0]!)) != null,
                    "RemoveTicket" => Open.RemoveAll(ticket => ticket.Id == (int)args[0]!) > 0 ? null : null,
                    "GetTicketBySenderId" => Open.Find(ticket => ticket.Sender.Id == (int)args[0]! && ticket is { Answered: false, IsAppeal: false }),
                    "UserHasTickets" => Open.Exists(ticket => ticket.Sender.Id == (int)args[0]! && ticket is { Answered: false, IsAppeal: false }),
                    "get_GetTickets" => Open,
                    _ => throw new NotSupportedException(method)
                }),
                Fake<IGameClientManager>((method, args) => method == "GetClientByUserId" && (int)args[0]! == 3 ? Reporter : null),
                Fake<IModeratorUserLookup>((method, args) => method == "GetUsername" ? $"Player{args[0]}" : null),
                Fake<IModeratorTicketStore>((_, _) => null), new FakeTimeProvider(Now),
                Fake<IRoomDataLoader>((_, args) => (args[1] = (uint)args[0]! == 42 ? new RoomData { Id = 42 } : null) != null),
                Store,
                Fake<IPlayerSanctionService>((method, args) =>
                {
                    Note(method, args[1..]);

                    return Task.FromResult(GivesNext);
                }),
                new TestRoomSettings(settings ?? []));
        }

        public uint[] Heard() => [.. ReporterSent.Select(packet => packet.Header)];

        public void Hang(uint id, InteractionType type, string data)
        {
            var items = (System.Collections.Concurrent.ConcurrentDictionary<uint, Item>)typeof(RoomItemHandling)
                .GetField("_wallItems", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(_items)!;
            items[id] = new()
            {
                Id = id,
                RoomId = 42,
                ExtraData = new LegacyDataFormat { Data = data },
                Definition = new() { ItemName = "photo", Type = ItemType.Wall, InteractionType = type }
            };
        }

        private bool Take(ModerationTicket ticket)
        {
            ticket.Id = ++_lastId;
            Open.Add(ticket);

            return true;
        }

        private object? Note(string what, object?[] args)
        {
            Done.Add($"{what} {string.Join(' ', args)}");

            return null;
        }
    }

    private sealed class Memory : IPlayerReportStore
    {
        public List<NewPlayerReport> Added { get; } = [];
        public List<string> Done { get; } = [];
        public IReadOnlyList<PlayerReport> Rows { get; set; } = [];
        public NewPlayerReport? Appealable { get; set; }
        public DateTimeOffset DecidedAfter { get; private set; }

        public int Add(NewPlayerReport report)
        {
            Added.Add(report);

            return Added.Count;
        }
        public void Remove(int reportId) => Done.Add($"remove {reportId}");
        public void Decide(int reportId, bool hadSanction, DateTimeOffset now) => Done.Add($"decide {reportId} {hadSanction}");
        public void DecideAppeal(int reportId, bool hadSanction, DateTimeOffset now) => Done.Add($"appeal {reportId} {hadSanction}");
        public IReadOnlyList<WaitingReport> Waiting { get; set; } = [];
        public IReadOnlyList<WaitingReport> Open() => Waiting;
        public IReadOnlyList<PlayerReport> Of(int userId, int count) => Rows;
        public NewPlayerReport? Appeal(int userId, int reportId, DateTimeOffset decidedAfter, DateTimeOffset now)
        {
            DecidedAfter = decidedAfter;
            var report = Appealable;
            Appealable = null;

            return report;
        }
    }
}
