using System.Collections.Immutable;
using System.Reflection;
using Dapper;
using Microsoft.Extensions.Time.Testing;
using Plus.Communication.Packets;
using Plus.Communication.Packets.Incoming.Moderation;
using Plus.Communication.Packets.Outgoing;
using Plus.Communication.Packets.Outgoing.Help;
using Plus.Communication.Packets.Outgoing.Moderation;
using Plus.Core.Language;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Moderation;
using Plus.HabboHotel.Moderation.Sanctions;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Users;
using Xunit;

namespace Plus.Tests;

public sealed class PlayerSanctionTests
{
    private static readonly DateTimeOffset Now = new(2042, 2, 3, 12, 0, 0, TimeSpan.Zero);
    private const string Steps = "ALERT,MUTE:1,BAN:18,BAN:168,BAN_PERMANENT";

    [Theory]
    [InlineData(0, "ALERT", 0)]
    [InlineData(1, "MUTE", 1)]
    [InlineData(2, "BAN", 18)]
    [InlineData(3, "BAN", 168)]
    [InlineData(4, "BAN_PERMANENT", SanctionStep.PermanentHours)]
    [InlineData(99, "BAN_PERMANENT", SanctionStep.PermanentHours)]
    public void EachSanctionOnProbationMakesTheNextOneHeavier(int earlier, string name, int hours)
    {
        var next = SanctionLadder.Parse(Steps).Next(earlier, SanctionStep.Alert);
        Assert.Equal((name, hours), (next.Name, next.Hours));
    }

    [Fact]
    public void ATopicCanAskForAHeavierMeasureButNotForALighterOne()
    {
        var ladder = SanctionLadder.Parse(Steps);
        Assert.Equal(SanctionStep.Ban(744), ladder.Next(0, SanctionStep.Ban(744)));
        Assert.Equal(SanctionStep.Ban(168), ladder.Next(3, SanctionStep.Ban(18)));
        Assert.Equal(SanctionStep.Ban(18), ladder.Next(2, new(SanctionKind.Mute, 100)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("nonsense,BAN:-4,MUTE,TRADE_LOCK:5")]
    public void AWrongSettingLeavesAnAlert(string text) => Assert.Equal(SanctionStep.Alert, SanctionLadder.Parse(text).Next(3, SanctionStep.Alert));

    [Fact]
    public void ARecordStartsAProbation()
    {
        var world = new World();
        world.Record.Add(2, new(SanctionKind.Mute, 1), new string('x', 600), "Staff");
        var (userId, sanction) = Assert.Single(world.Store.Rows);
        Assert.Equal((2, 500, Now, Now.AddDays(30)), (userId, sanction.Reason.Length, sanction.CreatedAt, sanction.ProbationEndsAt));
        Assert.Equal(new SanctionStep(SanctionKind.Mute, 1), world.Record.Next(2, SanctionStep.Alert));
    }

    [Fact]
    public void APlayerWithoutSanctionsReadsAnEmptyList()
    {
        var world = new World();
        world.Service.ShowOwn(world.Target);
        var (header, payload) = Assert.Single(world.TargetSent);
        Assert.Equal(ServerPacketHeader.SanctionStatusComposer, header);
        Assert.Equal(new byte[4], payload);
    }

    [Fact]
    public void APlayerReadsTheirSanctionsAndOnlyTheLastOneNamesTheNextMeasure()
    {
        var world = new World();
        world.Record.Add(2, SanctionStep.Alert, "", "Staff");
        world.Clock.Advance(TimeSpan.FromHours(36));
        world.Record.Add(2, SanctionStep.Ban(168), "scam", "Staff");
        world.Service.ShowOwn(world.Target);

        Assert.Equal(Payload(new SanctionStatusComposer([
            new(SanctionStep.Ban(168), "moderation.sanction.ban_days 7\nmoderation.sanction.reason scam", 30, 720, SanctionStep.Ban(18)),
            new(SanctionStep.Alert, "moderation.sanction.alert", 30, 684, null)])), Assert.Single(world.TargetSent).Payload);
    }

    [Fact]
    public void SanctionStatusKeepsTheOfficialFieldOrder()
    {
        var packet = new HabbiconTestSupport.RecordingPacket();
        new SanctionStatusComposer([new(new(SanctionKind.Mute, 1), "text", 30, 9, SanctionStep.Ban(18))]).Compose(packet);
        Assert.Equal([1, "MUTE", 1, 30, "text", true, 9, "BAN", 18, 30], packet.Writes);
        packet.Writes.Clear();
        new CfhSanctionComposer(4, 2, SanctionStep.Ban(18), 30).Compose(packet);
        Assert.Equal([4, 2, "BAN", 18, 30, false, "", ""], packet.Writes);
    }

    [Fact]
    public async Task StaffSeeTheMeasureOfATopicForAPlayerAndForAReport()
    {
        var world = new World();
        await new GetDefaultSanctionEvent(world.Service).Parse(world.Staff, HabbiconTestSupport.Incoming(-1, 2, 22));
        await new GetDefaultSanctionEvent(world.Service).Parse(world.Staff, HabbiconTestSupport.Incoming(4, -1, 9));
        world.Service.Preview(world.Staff, 5, -1, 9);
        Assert.Equal(2, world.StaffSent.Count);
        Assert.Equal(Payload(new CfhSanctionComposer(-1, 2, new(SanctionKind.Mute, 1), 30)), world.StaffSent[0].Payload);
        Assert.Equal(Payload(new CfhSanctionComposer(4, 2, SanctionStep.Ban(744), 30)), world.StaffSent[1].Payload);
    }

    [Theory]
    [InlineData(12, 0, "caution 2 Be nice.")]
    [InlineData(12, 1, "mute 2 60 Be nice.")]
    [InlineData(12, 2, "ban 2 18 Be nice.")]
    [InlineData(9, 0, "ban 2 744 moderation.sanction.default_message")]
    public async Task TheDefaultActionGivesTheNextMeasure(int topic, int earlier, string expected)
    {
        var world = new World();

        for (var index = 0; index < earlier; index++) {
            world.Record.Add(2, SanctionStep.Alert, "", "Staff");
        }

        world.Clock.Advance(TimeSpan.FromMinutes(1));
        Assert.True(await world.Service.GiveNext(world.Staff, 2, topic, ""));
        Assert.Equal([expected], world.Done);
    }

    [Fact]
    public async Task ASecondClickDoesNotGiveTheNextMeasure()
    {
        var world = new World();
        world.Record.Add(2, SanctionStep.Alert, "", "Staff");
        Assert.True(await world.Service.GiveNext(world.Staff, 2, 12, ""));
        Assert.Empty(world.Done);
        world.Clock.Advance(TimeSpan.FromSeconds(5));
        Assert.True(await world.Service.GiveNext(world.Staff, 2, 12, ""));
        Assert.Equal(["mute 2 60 Be nice."], world.Done);
    }

    [Fact]
    public void ASanctionThatStaffTookBackDoesNotCount()
    {
        var world = new World();
        world.Record.Add(2, SanctionStep.Alert, "", "Staff");
        world.Record.Add(2, new(SanctionKind.Mute, 1), "", "Staff");
        world.Record.End(2, SanctionKind.Mute);
        Assert.Equal(new SanctionStep(SanctionKind.Mute, 1), world.Record.Next(2, SanctionStep.Alert));
    }

    [Fact]
    public async Task ADefaultActionNeedsTheRightOfItsMeasureAndAKnownTopic()
    {
        var world = new World(PermissionKeys.ModerationTool, PermissionKeys.ModerationCaution);
        Assert.False(await world.Service.GiveNext(world.Staff, 2, 9, "x"));
        Assert.False(await world.Service.GiveNext(world.Staff, 2, 999, "x"));
        Assert.True(await world.Service.GiveNext(world.Staff, 2, 12, "x"));
        Assert.Equal(["caution 2 x"], world.Done);
    }

    [FoundationRuntimeDatabaseFact]
    public Task SanctionsAreKeptUntilTheirProbationEnds() => FoundationRuntimeDatabase.Run((database, connection) =>
    {
        connection.Execute("INSERT INTO users (id, username) VALUES (7, 'One')");
        connection.Execute(File.ReadAllText(HabbiconPacketTests.Repo("Database/Migrations/229_ReportsAndSanctions.sql")));
        Assert.Equal(0, connection.ExecuteScalar<int>("SELECT COUNT(*) FROM moderation_topic_actions WHERE message_text LIKE '%Boon%'"));
        var store = new PlayerSanctionStore(database);
        store.Add(7, new(new(SanctionKind.TradeLock, 24), "one", "Staff", Now, Now.AddDays(1)));
        store.Add(7, new(SanctionStep.BanPermanent, "two", "Staff", Now.AddHours(1), Now.AddDays(3)));
        Assert.Equal([new(SanctionStep.BanPermanent, "two", "Staff", Now.AddHours(1), Now.AddDays(3)), new(new(SanctionKind.TradeLock, 24), "one", "Staff", Now, Now.AddDays(1))],
            store.OnProbation(7, Now.AddHours(2)));
        Assert.Single(store.OnProbation(7, Now.AddDays(1)));
        Assert.Equal([7], store.PlayersOnProbation([7, 8], Now.AddDays(1)));
        Assert.Empty(store.PlayersOnProbation([7, 8], Now.AddDays(3)));
        Assert.Empty(store.OnProbation(7, Now.AddDays(3)));
        Assert.Equal(Now.AddHours(1), store.LastGivenAt(7));
        Assert.Null(store.LastGivenAt(8));
        store.End(7, SanctionKind.BanPermanent, Now.AddHours(2));
        Assert.Equal([new(SanctionKind.TradeLock, 24)], store.OnProbation(7, Now.AddHours(2)).Select(sanction => sanction.Step));

        return Task.CompletedTask;
    });

    internal static byte[] Payload(IServerPacket packet)
    {
        var (client, sent) = HabbiconTestSupport.Client(null);
        client.Send(packet);

        return Assert.Single(sent).Payload;
    }

    private sealed class World
    {
        public readonly MemoryStore Store = new();
        public readonly FakeTimeProvider Clock = new(Now);
        public readonly PlayerSanctionRecord Record;
        public readonly PlayerSanctionService Service;
        public readonly GameClient Staff, Target;
        public readonly List<(uint Header, byte[] Payload)> StaffSent, TargetSent;
        public readonly List<string> Done = [];

        public World(params string[] rights)
        {
            var granted = rights.Length > 0 ? rights : [PermissionKeys.ModerationTool, PermissionKeys.ModerationCaution, PermissionKeys.ModerationMute, PermissionKeys.ModerationBanSoft];
            (Staff, StaffSent) = HabbiconTestSupport.Client(new Habbo { Id = 1, Username = "Staff", Access = EditorTestSupport.Access(granted, 90) });
            (Target, TargetSent) = HabbiconTestSupport.Client(new Habbo { Id = 2, Username = "Target" });
            Record = new(Store, new TestRoomSettings(new() { ["moderation.sanction.ladder"] = Steps, ["moderation.sanction.probation_days"] = "30" }), Clock);
            var ticket = new ModerationTicket(4, 1, 9, Now, 1, new Habbo { Id = 3 }, Target.GetHabbo(), "help", null, []);
            var topics = new Dictionary<string, List<ModerationPresetActions>>
            {
                ["scamming"] = [new(9, 3, "mods", "scam", "", 0, 2678400, 0, 0, "ban")],
                ["behaviour"] = [new(12, 4, "mods", "bullying", "Be nice.", 0, 0, 0, 0, "alert"), new(22, 4, "mods", "flooding", "", 1, 0, 0, 0, "mute")]
            };
            Service = new(Record,
                Fake<IModerationManager>((method, args) =>
                {
                    if (method == "get_UserActionPresets") {
                        return topics;
                    }

                    Assert.Equal("TryGetTicket", method);
                    args[1] = ticket;

                    return (int)args[0]! == ticket.Id;
                }),
                Fake<IModeratorActionService>((method, args) => Note(method.ToLowerInvariant(), args[1..])),
                Fake<IModerationSanctionService>((_, args) =>
                {
                    var ban = (ModerationBanRequest)args[1]!;
                    Note("ban", [ban.UserId, ban.Hours, ban.Message]);

                    return Task.CompletedTask;
                }),
                Fake<ILanguageManager>((_, args) => args[0] + (args[0] switch
                {
                    "moderation.sanction.ban_days" => " %days%",
                    "moderation.sanction.reason" => " %reason%",
                    _ => ""
                })), Clock);
        }

        private object? Note(string what, object?[] args)
        {
            Done.Add($"{what} {string.Join(' ', args)}");

            return null;
        }
    }

    internal sealed class MemoryStore : IPlayerSanctionStore
    {
        public List<(int UserId, PlayerSanction Sanction)> Rows { get; } = [];
        public void Add(int userId, PlayerSanction sanction) => Rows.Insert(0, (userId, sanction));
        public IReadOnlyList<PlayerSanction> OnProbation(int userId, DateTimeOffset now) =>
            [.. Rows.Where(row => row.UserId == userId && row.Sanction.ProbationEndsAt > now).Select(row => row.Sanction)];
        public IReadOnlySet<int> PlayersOnProbation(IReadOnlyCollection<int> userIds, DateTimeOffset now) =>
            userIds.Where(id => OnProbation(id, now).Count > 0).ToHashSet();
        public void End(int userId, SanctionKind kind, DateTimeOffset now) => Rows.RemoveAt(Rows.FindIndex(row => row.UserId == userId && row.Sanction.Step.Kind == kind));
        public DateTimeOffset? LastGivenAt(int userId) => Rows.Where(row => row.UserId == userId).Select(row => (DateTimeOffset?)row.Sanction.CreatedAt).Max();
    }

    internal static T Fake<T>(Func<string, object?[], object?> call) where T : class
    {
        var proxy = DispatchProxy.Create<T, FakeProxy>();
        ((FakeProxy)(object)proxy).Call = call;

        return proxy;
    }

    public class FakeProxy : DispatchProxy
    {
        public Func<string, object?[], object?> Call { get; set; } = null!;
        protected override object? Invoke(MethodInfo? method, object?[]? args) => Call(method!.Name, args!);
    }
}
