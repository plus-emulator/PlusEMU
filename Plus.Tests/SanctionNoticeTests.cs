using System.Net;
using Plus.Communication.Packets;
using Plus.Communication.Packets.Outgoing;
using Plus.Communication.Packets.Outgoing.Moderation;
using Plus.Core.Language;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Moderation;
using Plus.HabboHotel.Moderation.Sanctions;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Rooms.Chat.Commands.Moderator;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.UserData;
using Microsoft.Extensions.Time.Testing;
using Xunit;
using static Plus.Tests.PlayerSanctionTests;

namespace Plus.Tests;

public sealed class SanctionNoticeTests
{
    private static readonly DateTimeOffset Now = new(2042, 2, 3, 12, 0, 0, TimeSpan.Zero);
    private readonly List<string> _records = [];
    private readonly GameClient _staff, _target;
    private readonly List<(uint Header, byte[] Payload)> _sent;
    private readonly IPlayerSanctionRecord _record;
    private bool _online = true;

    public SanctionNoticeTests()
    {
        _staff = HabbiconTestSupport.Client(new Habbo { Id = 1, Username = "Staff", Access = EditorTestSupport.Access([], 90) }).Client;
        (_target, _sent) = HabbiconTestSupport.Client(new Habbo { Id = 2, Username = "Target", Access = EditorTestSupport.Access([], 10) });
        _target.GetHabbo().Client = _target;
        _record = Fake<IPlayerSanctionRecord>((_, args) =>
        {
            var step = (SanctionStep)args[1]!;
            _records.Add($"{args[0]} {step.Name} {step.Hours} {args[2]} {args[3]}");

            return null;
        });
    }

    [Fact]
    public void ACautionIsShownAndCounted()
    {
        Actions().Caution(_staff, 2, "Be nice");
        Assert.Equal(Payload(new ModeratorCautionComposer("Be nice", "https://example.com/rules")), Assert.Single(_sent).Payload);
        Assert.Equal(["2 ALERT 0 Be nice Staff"], _records);
    }

    [Fact]
    public void AMessageOfStaffIsNoSanction()
    {
        Actions().Message(_staff, 2, "Hello");
        Assert.Equal(ServerPacketHeader.ModeratorMessageComposer, Assert.Single(_sent).Header);
        Assert.Empty(_records);
    }

    [Fact]
    public void APlayerWhoLeftStillGetsTheSanction()
    {
        _online = false;
        Actions().Caution(_staff, 2, "Be nice");
        Actions().Mute(_staff, 2, 61, "Be nice");
        Assert.Empty(_sent);
        Assert.Equal(["2 ALERT 0 Be nice Staff", "2 MUTE 2 Be nice Staff"], _records);
    }

    [Fact]
    public async Task TradeLocksAreCounted()
    {
        await new TradeModerationService(Fake<IUserDataFactory>((_, _) => Task.FromResult(true)), Clients(), Access(), Locks(), _record).Lock(_staff, 2, 2880, "scam");
        await new TradeBanCommand(Locks(), _record).Execute(_staff, null!, _target.GetHabbo(), ["3"]);
        Assert.Equal(["2 TRADE_LOCK 48 scam Staff", "2 TRADE_LOCK 72  Staff"], _records);
    }

    [Fact]
    public async Task APlayerReadsTheBanBeforeTheConnectionCloses()
    {
        var closedAfter = -1;
        _target.DisconnectRequested = () => closedAfter = _sent.Count;
        await new ModerationSanctionService(Clients(), Users(), Fake<IModerationManager>((_, _) => Task.CompletedTask), new FakeTimeProvider(Now))
            .Ban(_staff, new(2, "scam", 2, false, false));
        Assert.Equal(1, closedAfter);
        Assert.Equal(Payload(new BanInfoComposer(ModerationBanType.Username, "scam", 7200)), Assert.Single(_sent).Payload);
    }

    [Fact]
    public async Task AnOfflinePlayerCanBeBanned()
    {
        _online = false;
        var bans = new List<string>();
        var moderation = Fake<IModerationManager>((_, args) =>
        {
            bans.Add($"{args[1]} {args[2]}");

            return Task.CompletedTask;
        });
        await new ModerationSanctionService(Clients(), Users(), moderation, new FakeTimeProvider(Now), Access()).Ban(_staff, new(2, "scam", 2, false, false));
        Assert.Equal(["2 Target"], bans);
    }

    [Theory]
    [InlineData(ModerationBanType.Username)]
    [InlineData(ModerationBanType.Machine)]
    [InlineData(ModerationBanType.Ip)]
    public async Task ABannedPlayerReadsWhyTheyCannotEnter(ModerationBanType banned)
    {
        var moderation = Fake<IModerationManager>((method, args) =>
        {
            if (method == "IsBanned") {
                args[2] = new ModerationBan(ModerationBanType.Username, "Target", "scam", Now.AddHours(1));
            }

            return (ModerationBanType)args[0]! == banned;
        });
        _target.RemoteAddress = new(IPAddress.Parse("203.0.113.7"), true);
        var users = Fake<IUserDataFactory>((_, _) => Task.FromResult("Target"));
        Assert.False(await new BanLoginCheckTask(moderation, users, Fake<ILanguageManager>((_, args) => args[0]), new FakeTimeProvider(Now)).CanLogin(_target, 2));
        IServerPacket expected = banned == ModerationBanType.Username ? new BanInfoComposer(ModerationBanType.Username, "scam", 3600)
            : new UserBannedComposer("moderation.ban.other_account");
        Assert.Equal(Payload(expected), Assert.Single(_sent).Payload);
    }

    private ModeratorActionService Actions() => new(Clients(), Users(), null!, Access(), null!, Fake<IModeratorActionStore>((_, _) => null), _record,
        new TestRoomSettings(new() { ["moderation.info_url"] = "https://example.com/rules" }));
    private IGameClientManager Clients() => Fake<IGameClientManager>((_, _) => _online ? _target : null);
    private IModeratorUserLookup Users() => Fake<IModeratorUserLookup>((method, _) => method == "GetUsername" ? "Target" : _online ? _target.GetHabbo() : null);
    private static IAccessControl Access() => Fake<IAccessControl>((_, _) => true);
    private static ITradingLockService Locks() => Fake<ITradingLockService>((_, _) => Now);
}
