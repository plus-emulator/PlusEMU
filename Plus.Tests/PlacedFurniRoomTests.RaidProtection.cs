using System.Text;
using Plus.Communication.Packets.Incoming.Rooms.Raids;
using Plus.Communication.Packets.Outgoing;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.Instance;
using Plus.HabboHotel.Rooms.Queue;
using Plus.HabboHotel.Rooms.Raids;
using Plus.HabboHotel.Users;
using Xunit;

namespace Plus.Tests;

public partial class PlacedFurniRoomTests
{
    private static readonly RaidProtectionSettings Protected = RaidProtectionSettings.Default with { IsEnabled = true };
    private readonly Dictionary<string, string> _raidSettings = new()
    {
        [RaidProtectionService.EnabledSetting] = "1",
        [RaidProtectionService.VisitorsSettings[1]] = "3"
    };
    private readonly RaidStore _raidStore = new();
    private readonly List<(int UserId, DateTimeOffset ExpiresAt)> _raidBans = [];
    private readonly List<TestClient> _online = [];
    private RaidProtectionService _raids = null!;

    [Fact]
    public void ARaidBansThePlayersWhoCameWithItAndNobodyElse()
    {
        RaidRoom(Protected);
        var inside = Come(10);
        _interactionClock.Now += TimeSpan.FromMinutes(1);
        _room.UsersWithRights = [11];
        var group = GroupWithAdmins();
        group.PublishJoin(12);
        group.AdminOnlyDeco = 1;
        _room.Group = group;
        var friends = new[] { Come(11), Come(12), Come(13, PermissionKeys.RoomOwnerAny) };

        var raiders = new[] { Come(20), Come(21), Come(22) };

        Assert.All([inside, .. friends], client => Assert.Same(_room, client.GetHabbo().CurrentRoom));
        Assert.All(raiders, client => Assert.Null(client.GetHabbo().CurrentRoom));
        Assert.Equal([(20, _interactionClock.Now.AddSeconds(900)), (21, _interactionClock.Now.AddSeconds(900)), (22, _interactionClock.Now.AddSeconds(900))], _raidBans.Order());
        Assert.Equal(_interactionClock.Now, _raidStore.RaidAt);
        raiders[0].Sent.Clear();
        raiders[0].GetHabbo().PrepareRoom(RoomId, "");
        Assert.Equal(4, Int(raiders[0], ServerPacketHeader.CantConnectComposer));
    }

    [Fact]
    public void AKickRemovesTheRaidersWithoutABan()
    {
        RaidRoom(Protected with { Action = RaidAction.Kick });

        var raiders = new[] { Come(20), Come(21), Come(22) };

        Assert.All(raiders, client => Assert.Null(client.GetHabbo().CurrentRoom));
        Assert.Empty(_raidBans);
    }

    [Fact]
    public void RegularVisitorsAreNoRaiders()
    {
        RaidRoom(Protected);
        _raidStore.Regulars = [20];

        var visitors = new[] { Come(20), Come(21), Come(22) };
        Assert.All(visitors, client => Assert.Same(_room, client.GetHabbo().CurrentRoom));

        Come(23);
        Assert.Same(_room, visitors[0].GetHabbo().CurrentRoom);
        Assert.Null(visitors[1].GetHabbo().CurrentRoom);
    }

    [Fact]
    public void TheOwnerHearsOfARaidOnce()
    {
        RaidRoom(Protected);
        var owner = Come(99);

        Come(20);
        Come(21);
        Come(22);
        Come(23);

        Assert.Equal("raid.protection.active_alert", Notification(Assert.Single(owner.Packets, IsNotification).Body));
    }

    [Fact]
    public void WithoutProtectionARaidIsOnlyReported()
    {
        RaidRoom(RaidProtectionSettings.Default);
        var owner = Online(99);

        var visitors = new[] { Come(20), Come(21), Come(22) };

        Assert.All(visitors, client => Assert.Same(_room, client.GetHabbo().CurrentRoom));
        var alert = Assert.Single(owner.Packets, IsNotification).Body;
        Assert.Equal("raid.protection.shadow_alert", Notification(alert));
        Assert.Contains($"event:navigator/raidprotection/{RoomId}", Encoding.UTF8.GetString(alert));
        Assert.DoesNotContain(visitors[0].Packets, IsNotification);
    }

    [Fact]
    public void AHotelWithoutTheFeatureDoesNothing()
    {
        _raidSettings[RaidProtectionService.EnabledSetting] = "0";
        RaidRoom(Protected);
        var owner = Come(99);

        Assert.All([Come(20), Come(21), Come(22)], client => Assert.Same(_room, client.GetHabbo().CurrentRoom));
        Save(owner, Protected);

        Assert.DoesNotContain(owner.Packets, IsNotification);
        Assert.Equal(RaidProtectionResult.Disabled, Result(owner));
    }

    [Theory]
    [InlineData(RaidSensitivity.Low, false, false)]
    [InlineData(RaidSensitivity.Medium, true, false)]
    [InlineData(RaidSensitivity.High, true, true)]
    public void TheGuardStopsVisitorsForAWhileAfterARaid(RaidSensitivity sensitivity, bool stopsNewAccounts, bool stopsEverybody)
    {
        RaidRoom(Protected with { Action = RaidAction.Kick, IsGuardEnabled = true, GuardSensitivity = sensitivity });
        var raider = Come(20);
        Come(21);
        Come(22);
        _interactionClock.Now += TimeSpan.FromMinutes(5);
        raider.GetHabbo().PrepareRoom(RoomId, "");
        Assert.Equal((3, "na"), Refusal(raider));

        Assert.Equal(stopsNewAccounts, Come(30, _interactionClock.Now.AddHours(-1)).GetHabbo().CurrentRoom == null);
        Assert.Equal(stopsEverybody, Come(31, _interactionClock.Now.AddYears(-1)).GetHabbo().CurrentRoom == null);
        Assert.Same(_room, Come(99).GetHabbo().CurrentRoom);

        _interactionClock.Now += TimeSpan.FromMinutes(11);
        Assert.Same(_room, Come(32, _interactionClock.Now.AddHours(-1)).GetHabbo().CurrentRoom);
    }

    [Fact]
    public void RaidersInTheLineOfAFullRoomLeaveItToo()
    {
        RaidRoom(Protected);
        _room.UsersMax = 1;
        _room.SetQueue(new RoomQueue(_room, Entry(), new TestRoomSettings(_queueSettings), _interactionClock, _entries.Add));

        Come(20);
        var waiting = new[] { Come(21), Come(22) };

        Assert.All(waiting, client =>
        {
            Assert.Null(client.GetHabbo().QueuePlace);
            Assert.Equal(4, Int(client, ServerPacketHeader.CantConnectComposer));
        });
        Assert.False(_room.Queue!.HasWaiting);
        Assert.Equal(3, _raidBans.Count);
    }

    [Fact]
    public void TheOwnerReadsAndSavesTheSettings()
    {
        RaidRoom(RaidProtectionSettings.Default);
        var owner = Come(99);

        Request(owner);
        Assert.Equal(31, Last(owner, ServerPacketHeader.RaidProtectionSettingsComposer).Length);

        Save(owner, Protected);
        Assert.Equal((RaidProtectionResult.ConfirmationNeeded, null), (Result(owner), _raidStore.Saved));
        Save(owner, Protected, isConfirmed: true);
        Assert.Equal((RaidProtectionResult.Saved, Protected), (Result(owner), _raidStore.Saved));
        Save(owner, Protected with { BanSeconds = 7 });
        Assert.Equal((RaidProtectionResult.Invalid, Protected), (Result(owner), _raidStore.Saved));
        Save(owner, Protected with { BanSeconds = 300 });
        Assert.Equal(RaidProtectionResult.Saved, Result(owner));
        _raidStore.Fails = true;
        Save(owner, RaidProtectionSettings.Default);
        Assert.Equal(RaidProtectionResult.NotSaved, Result(owner));
        Assert.True(_room.Raids!.Settings.IsEnabled);
        Save(owner, Protected, room: RoomId + 1);
        Assert.Equal(RaidProtectionResult.NoRoom, Result(owner));
    }

    [Fact]
    public void AVisitorCannotReadOrSaveTheSettings()
    {
        RaidRoom(Protected);
        _room.UsersWithRights = [20];
        var visitor = Come(20);

        Request(visitor);
        Save(visitor, RaidProtectionSettings.Default);

        Assert.DoesNotContain(ServerPacketHeader.RaidProtectionSettingsComposer, visitor.Sent);
        Assert.Equal(RaidProtectionResult.NoPermission, Result(visitor));
        Assert.Equal(0, Last(visitor, ServerPacketHeader.RaidProtectionSettingsResultComposer)[8]);
        Assert.True(_room.Raids!.Settings.IsEnabled);
    }

    [Fact]
    public void TurningTheProtectionOnDuringARaidActsAtOnce()
    {
        RaidRoom(RaidProtectionSettings.Default);
        var owner = Come(99);
        var raiders = new[] { Come(20), Come(21), Come(22) };

        Save(owner, Protected, isConfirmed: true);

        Assert.All(raiders, client => Assert.Null(client.GetHabbo().CurrentRoom));
        Assert.Equal(3, _raidBans.Count);
    }

    [Fact]
    public void ARoomThatLoadsAgainKnowsItsRaid()
    {
        RaidRoom(Protected with { Action = RaidAction.Kick, IsGuardEnabled = true, GuardSensitivity = RaidSensitivity.Low });
        var raider = Come(20);
        Come(21);
        Come(22);

        _raids.Load(_room);
        raider.GetHabbo().PrepareRoom(RoomId, "");

        Assert.Equal((3, "na"), Refusal(raider));
    }

    private void RaidRoom(RaidProtectionSettings settings)
    {
        _room.OwnerId = 99;
        _room.UsersMax = 50;
        _room.UsersWithRights = [];
        _room.SetBans(new BansComponent(_room, Proxy<IRoomBanStore>((method, args) =>
        {
            if (method.EndsWith(nameof(IRoomBanStore.Save), StringComparison.Ordinal)) {
                _raidBans.Add(((int)args[1]!, (DateTimeOffset)args[2]!));
            }

            return null;
        }), _interactionClock, []));
        _raidStore.Loaded = settings;
        _raids = new RaidProtectionService(_raidStore, new TestGameClientManager(id => _online.FirstOrDefault(client => client.GetHabbo().Id == id)),
            new TestRoomSettings(_raidSettings), _interactionClock, TestLogging.For<RaidProtectionService>());
        _raids.Load(_room);
    }

    private TestClient Come(int id, params string[] rights) => Knock(id, _raids, rights);

    private TestClient Come(int id, DateTimeOffset createdAt) => Knock(id, _raids, [], createdAt);

    private TestClient Online(int id)
    {
        var client = new TestClient();
        client.SetHabbo(new Habbo { Id = id, Username = $"player{id}", Client = client, Access = EditorTestSupport.Access([]) });
        _online.Add(client);

        return client;
    }

    private void Request(TestClient client) =>
        new GetRaidProtectionSettingsEvent(_raids).Parse(client, ClientPacket((int)RoomId)).GetAwaiter().GetResult();

    private void Save(TestClient client, RaidProtectionSettings settings, bool isConfirmed = false, uint room = RoomId) =>
        new SaveRaidProtectionSettingsEvent(_raids).Parse(client, ClientPacket((int)room, settings.IsEnabled, (int)settings.Sensitivity, (int)settings.Action, settings.BanSeconds,
            settings.IsGuardEnabled, settings.GuardSeconds, (int)settings.GuardSensitivity, isConfirmed)).GetAwaiter().GetResult();

    private static RaidProtectionResult Result(TestClient client) => (RaidProtectionResult)Last(client, ServerPacketHeader.RaidProtectionSettingsResultComposer)[7];

    private static bool IsNotification((uint Header, byte[] Body) packet) => packet.Header == ServerPacketHeader.RoomNotificationComposer;

    private static string Notification(byte[] body) => Encoding.UTF8.GetString(body, 2, body[1]);

    private sealed class RaidStore : IRaidProtectionStore
    {
        public RaidProtectionSettings Loaded = RaidProtectionSettings.Default;
        public RaidProtectionSettings? Saved;
        public DateTimeOffset? RaidAt;
        public int[] Regulars = [];
        public bool Fails;

        public SavedRaidProtection Load(uint roomId) => new(Loaded, null);

        public void Save(uint roomId, RaidProtectionSettings settings)
        {
            if (Fails) {
                throw new InvalidOperationException("The settings are not saved.");
            }

            Saved = settings;
        }

        public void SaveRaid(uint roomId, DateTimeOffset startedAt) => RaidAt = startedAt;

        public Task<IReadOnlyCollection<int>> FindRegulars(uint roomId, IReadOnlyCollection<int> userIds, DateTimeOffset before, DateTimeOffset? lastRaidAt) =>
            Task.FromResult<IReadOnlyCollection<int>>(Regulars);
    }
}
