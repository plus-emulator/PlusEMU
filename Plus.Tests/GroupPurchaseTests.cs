using System.Buffers.Binary;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using Dapper;
using Plus.Communication.Flash;
using Plus.Communication.Packets.Incoming.Groups;
using Plus.Communication.Packets.Outgoing;
using Plus.Communication.Revisions;
using Plus.Core.Settings;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Groups;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.Chat.Filter;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.Authentication;
using Xunit;

namespace Plus.Tests;

[CollectionDefinition("Group purchase", DisableParallelization = true)]
public class GroupPurchaseCollection;

[Collection("Group purchase")]
public class GroupPurchaseTests
{
    private readonly RoomData _room = new() { Id = 42, OwnerId = 7 };
    private readonly Group _group = GroupPurchaseTestSupport.Group(99);
    private readonly TestClient _client = new();
    private readonly PurchaseGroupEvent _handler;
    private string? _createdBadge;
    private bool _createSucceeds = true;
    private bool _creationThrows;
    private int _memberships;
    private string _cost = "150";
    private Func<string, string> _filter = text => text;
    private string _expectedName = "test";
    private string _expectedDescription = "description";

    public GroupPurchaseTests()
    {
        _client.SetHabbo(new Habbo { Id = 7, Credits = 1000, Access = Plus.HabboHotel.Permissions.UserAccess.Create([], [new(Plus.HabboHotel.Permissions.PermissionKeys.ClubAccess, false)]) });
        var groups = Proxy<IGroupManager>((method, args) =>
        {
            if (method == "get_BadgePartIds") {
                return GroupBadgeTestIds.Habbo;
            }

            Assert.Equal("TryCreateGroup", method);
            Assert.Equal(1000, _client.GetHabbo().Credits);
            Assert.Null(_room.Group);
            Assert.Equal(0, _room.GroupId);
            Assert.Empty(_client.Sent);
            Assert.Equal(_expectedName, args[1]);
            Assert.Equal(_expectedDescription, args[2]);
            Assert.Equal((uint)42, args[3]);
            Assert.Equal(1, args[5]);
            Assert.Equal(1, args[6]);
            _createdBadge = (string)args[4]!;

            if (_creationThrows) {
                throw new InvalidOperationException("write failed");
            }

            if (_createSucceeds) {
                _client.GetHabbo().Credits -= (int)args[7]!;
            }

            args[8] = _group;

            return _createSucceeds;
        });
        _handler = Handler(groups);
    }

    private PurchaseGroupEvent Handler(IGroupManager groups)
    {
        var roomLoader = Proxy<IRoomDataLoader>((method, args) =>
        {
            Assert.Equal(nameof(IRoomDataLoader.TryGetData), method);
            Assert.Equal((uint)42, args[0]);
            args[1] = _room;

            return true;
        });
        var filter = Proxy<IWordFilterManager>((_, args) => _filter((string)args[0]!));
        var settings = Proxy<ISettingsManager>((_, _) => _cost);

        return new PurchaseGroupEvent(new GroupPurchaseService(
            groups, roomLoader, filter, settings, new AccountSessionGate(), new TestGroupLimits(),
            Proxy<IGroupParticipationStore>((method, _) => method == nameof(IGroupParticipationStore.CountMemberships) ? _memberships : throw new NotSupportedException(method)),
            Proxy<IRoomManager>((method, _) => method == nameof(IRoomManager.TryGetRoom) ? false : throw new NotSupportedException(method)), null!,
            TestLogging.For<GroupPurchaseService>()));
    }

    [FoundationRuntimeDatabaseFact]
    public Task GroupPurchaseCommitsTheChargeWithMembershipAndRoomRights() => FoundationRuntimeDatabase.Run(async (database, connection) =>
    {
        FoundationRuntimeSmokeTests.Seed(connection);
        connection.Execute("""
            UPDATE users SET credits = 1000 WHERE id = 7;
            INSERT INTO room_rights (room_id, user_id) VALUES (42, 8)
            """);
        var groups = new GroupManager(TestLogging.For<GroupManager>(), database, new GroupMembershipLoader(database), TimeProvider.System);
        await groups.Start();
        var handler = Handler(groups);

        foreach (var write in new[] { "DELETE ON room_rights", "UPDATE ON users" }) {
            connection.Execute($"CREATE TRIGGER refuse BEFORE {write} FOR EACH ROW SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'refused'");
            await handler.Parse(_client, PurchasePacket(3, 1));
            Assert.Equal(1000, connection.QuerySingle<int>("SELECT credits FROM users WHERE id = 7"));
            Assert.Equal(0, connection.QuerySingle<int>("SELECT COUNT(*) FROM `groups` WHERE room_id = 42"));
            Assert.Equal(0, connection.QuerySingle<int>("SELECT COUNT(*) FROM group_memberships WHERE user_id = 7"));
            Assert.Equal(0, connection.QuerySingle<int>("SELECT group_id FROM rooms WHERE id = 42"));
            Assert.Equal(8, connection.QuerySingle<int>("SELECT user_id FROM room_rights WHERE room_id = 42"));
            Assert.Equal(1000, _client.GetHabbo().Credits);
            Assert.Null(_room.Group);
            Assert.Equal([ServerPacketHeader.BroadcastMessageAlertComposer], _client.Sent);
            _client.Sent.Clear();
            connection.Execute("DROP TRIGGER refuse");
        }

        await handler.Parse(_client, PurchasePacket(3, 1));
        Assert.Equal(850, connection.QuerySingle<int>("SELECT credits FROM users WHERE id = 7"));
        Assert.Equal(850, _client.GetHabbo().Credits);
        Assert.NotNull(_room.Group);
        Assert.Equal(_room.Group.Id, connection.QuerySingle<int>("SELECT group_id FROM rooms WHERE id = 42"));
        Assert.Equal(_room.Group.Id, connection.QuerySingle<int>("SELECT group_id FROM group_memberships WHERE user_id = 7 AND `rank` = 1"));
        Assert.Equal(0, connection.QuerySingle<int>("SELECT COUNT(*) FROM room_rights WHERE room_id = 42"));
        Assert.Equal([
            ServerPacketHeader.CreditBalanceComposer,
            ServerPacketHeader.PurchaseOKComposer,
            ServerPacketHeader.RoomForwardComposer,
            ServerPacketHeader.NewGroupInfoComposer
        ], _client.Sent);
    });

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(5)]
    public async Task SelectedBadgePartsCreateGroupAndChargeOnce(int partCount)
    {
        var packet = PurchasePacket(partCount * 3, partCount);
        await _handler.Parse(_client, packet);

        Assert.Empty(packet.Buffer.ToArray());
        Assert.Equal("b01014" + string.Concat(Enumerable.Repeat("s02024", partCount - 1)), _createdBadge);
        Assert.Same(_group, _room.Group);
        Assert.Equal(_group.Id, _room.GroupId);
        Assert.Equal(850, _client.GetHabbo().Credits);
        Assert.Contains(ServerPacketHeader.NewGroupInfoComposer, _client.Sent);
        Assert.Contains(ServerPacketHeader.CreditBalanceComposer, _client.Sent);
        Assert.Equal([
            ServerPacketHeader.CreditBalanceComposer,
            ServerPacketHeader.PurchaseOKComposer,
            ServerPacketHeader.RoomForwardComposer,
            ServerPacketHeader.NewGroupInfoComposer
        ], _client.Sent);

        await _handler.Parse(_client, PurchasePacket(partCount * 3, partCount));
        Assert.Equal(850, _client.GetHabbo().Credits);
        Assert.Single(_client.Sent, id => id == ServerPacketHeader.NewGroupInfoComposer);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(4, 1)]
    [InlineData(18, 6)]
    [InlineData(6, 1)]
    public async Task MalformedBadgeDoesNotChargeOrCreate(int count, int parts)
    {
        await _handler.Parse(_client, PurchasePacket(count, parts));
        AssertUnpurchased();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(65)]
    public async Task UnknownSymbolEditorIdDoesNotChargeOrCreate(int symbolId)
    {
        await _handler.Parse(_client, PurchasePacket(6, 2, symbolId));
        AssertUnpurchased();
    }

    [Fact]
    public async Task AFilteredNameAndDescriptionStayWithinTheColumnSizes()
    {
        var padding = new string('x', 300);
        _filter = text => text + padding;
        _expectedName = ("test" + padding)[..50];
        _expectedDescription = ("description" + padding)[..255];

        await _handler.Parse(_client, PurchasePacket(3, 1));

        Assert.Same(_group, _room.Group);
        Assert.Equal(850, _client.GetHabbo().Credits);
    }

    [Fact]
    public async Task AnotherOwnersRoomDoesNotChargeOrCreate()
    {
        _room.OwnerId = 8;
        await _handler.Parse(_client, PurchasePacket(3, 1));
        AssertUnpurchased();
    }

    [Fact]
    public async Task ExistingRoomGroupSendsTheEditFailureAndDoesNotChargeOrCreate()
    {
        _room.Group = _group;
        _room.GroupId = _group.Id;

        await _handler.Parse(_client, PurchasePacket(3, 1));

        Assert.Equal(1000, _client.GetHabbo().Credits);
        Assert.Null(_createdBadge);
        Assert.Equal(new[] { ServerPacketHeader.GuildEditFailedComposer }, _client.Sent);
    }

    [Fact]
    public async Task AUserAtHisGroupLimitCreatesNoGroup()
    {
        _memberships = 50;
        var (client, sent) = HabbiconTestSupport.Client(new Habbo { Id = 7, Credits = 1000, Access = _client.GetHabbo().Access });

        await _handler.Parse(client, PurchasePacket(3, 1));

        Assert.Equal(1000, client.GetHabbo().Credits);
        Assert.Null(_createdBadge);
        var (header, body) = Assert.Single(sent);
        Assert.Equal(ServerPacketHeader.GuildEditFailedComposer, header);
        Assert.Equal(3, BinaryPrimitives.ReadInt32BigEndian(body));
    }

    [Fact]
    public async Task NoClubAccessSendsTheEditFailureAndDoesNotChargeOrCreate()
    {
        _client.GetHabbo().Access = Plus.HabboHotel.Permissions.UserAccess.Empty;
        await _handler.Parse(_client, PurchasePacket(3, 1));
        Assert.Equal(1000, _client.GetHabbo().Credits);
        Assert.Null(_createdBadge);
        Assert.Equal(new[] { ServerPacketHeader.GuildEditFailedComposer }, _client.Sent);
    }

    [Theory]
    [InlineData("\u0001")]
    [InlineData("                                                  x")]
    public async Task ANameThatIsBlankAfterCleaningSendsTheEditFailureAndDoesNotChargeOrCreate(string name)
    {
        await _handler.Parse(_client, PurchasePacket(3, 1, name: name));

        Assert.Equal(1000, _client.GetHabbo().Credits);
        Assert.Null(_createdBadge);
        Assert.Equal(new[] { ServerPacketHeader.GuildEditFailedComposer }, _client.Sent);
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("2147483648")]
    [InlineData("invalid")]
    public async Task InvalidConfiguredCostDoesNotChargeOrCreate(string cost)
    {
        _cost = cost;
        await _handler.Parse(_client, PurchasePacket(3, 1));
        AssertUnpurchased();
    }

    [Fact]
    public async Task InsufficientCreditsDoNotCreateGroup()
    {
        _client.GetHabbo().Credits = 149;
        await _handler.Parse(_client, PurchasePacket(3, 1));
        Assert.Equal(149, _client.GetHabbo().Credits);
        Assert.Null(_createdBadge);
        Assert.Null(_room.Group);
        Assert.Equal(0, _room.GroupId);
    }

    [Fact]
    public async Task FailedCreationDoesNotCharge()
    {
        _createSucceeds = false;
        await _handler.Parse(_client, PurchasePacket(3, 1));
        Assert.Equal(1000, _client.GetHabbo().Credits);
        Assert.Null(_room.Group);
        Assert.DoesNotContain(ServerPacketHeader.CreditBalanceComposer, _client.Sent);
        Assert.DoesNotContain(ServerPacketHeader.NewGroupInfoComposer, _client.Sent);
        Assert.Equal(0, _room.GroupId);
    }

    [Fact]
    public async Task CurrentRoomPurchaseDoesNotSendRoomForward()
    {
        var currentRoom = (Room)RuntimeHelpers.GetUninitializedObject(typeof(Room));
        typeof(Room).GetField("_data", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(currentRoom, _room);
        _client.GetHabbo().CurrentRoom = currentRoom;

        await _handler.Parse(_client, PurchasePacket(3, 1));

        Assert.Equal(_group.Id, _room.GroupId);
        Assert.Same(_group, _room.Group);
        Assert.Equal([
            ServerPacketHeader.CreditBalanceComposer,
            ServerPacketHeader.PurchaseOKComposer,
            ServerPacketHeader.NewGroupInfoComposer
        ], _client.Sent);
    }

    [Fact]
    public async Task ClosedWalletDoesNotCreateOrPublish()
    {
        typeof(Habbo).GetField("_disconnected", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(_client.GetHabbo(), true);

        await _handler.Parse(_client, PurchasePacket(3, 1));

        AssertUnpurchased();
    }

    [Fact]
    public async Task CreationExceptionDoesNotChargeOrPublish()
    {
        _creationThrows = true;

        await _handler.Parse(_client, PurchasePacket(3, 1));

        Assert.Equal(1000, _client.GetHabbo().Credits);
        Assert.Null(_room.Group);
        Assert.Equal(0, _room.GroupId);
        Assert.DoesNotContain(ServerPacketHeader.CreditBalanceComposer, _client.Sent);
        Assert.DoesNotContain(ServerPacketHeader.NewGroupInfoComposer, _client.Sent);
    }

    private void AssertUnpurchased()
    {
        Assert.Equal(1000, _client.GetHabbo().Credits);
        Assert.Null(_createdBadge);
        Assert.Null(_room.Group);
        Assert.Equal(0, _room.GroupId);
        Assert.Empty(_client.Sent);
    }

    private static FlashIncomingPacket PurchasePacket(int count, int parts, int symbolId = 22, string name = "test")
    {
        using var stream = new MemoryStream();

        foreach (var text in new[] { name, "description" }) {
            var bytes = Encoding.UTF8.GetBytes(text);
            var length = new byte[2];
            BinaryPrimitives.WriteUInt16BigEndian(length, (ushort)bytes.Length);
            stream.Write(length);
            stream.Write(bytes);
        }

        var values = new List<int> { 42, 1, 1, count };

        for (var part = 0; part < parts; part++) {
            values.AddRange(new[] { part == 0 ? 1 : symbolId, part == 0 ? 1 : 2, 4 });
        }

        foreach (var value in values) {
            var bytes = new byte[4];
            BinaryPrimitives.WriteInt32BigEndian(bytes, value);
            stream.Write(bytes);
        }

        return new FlashIncomingPacket { Buffer = stream.ToArray() };
    }

    private static T Proxy<T>(Func<string, object?[], object?> call) where T : class
    {
        var proxy = DispatchProxy.Create<T, TestProxy>();
        ((TestProxy)(object)proxy).Call = call;

        return proxy;
    }

    public class TestProxy : DispatchProxy
    {
        public Func<string, object?[], object?> Call = null!;
        protected override object? Invoke(MethodInfo? method, object?[]? args) => Call(method!.Name, args!);
    }

    private sealed class TestClient : GameClient
    {
        public List<uint> Sent { get; } = new();
        public TestClient() : base(TestGameServer.Instance, new FlashPacketFactory(), TestLogging.GameClient)
        {
            Revision = new Revision
            {
                InternalIdToOutgoingIdMapping = typeof(ServerPacketHeader).GetFields()
                    .Where(field => field.IsLiteral && field.FieldType == typeof(uint))
                    .Select(field => (uint)field.GetRawConstantValue()!).Distinct().ToDictionary(id => id)
            };
            SendCallback = _ => false;
        }
        internal override (bool Complete, bool Malformed, uint MessageId, int HeaderLength, int Length) GetMessageIdAndPacketLength(ReadOnlyMemory<byte> buffer) =>
            (true, false, 0, 0, 0);
        public override void CreateHeader(Memory<byte> memory, uint messageId) => Sent.Add(messageId);
    }

}

internal static class GroupPurchaseTestSupport
{
    internal static Group Group(int id)
    {
        var group = (Group)RuntimeHelpers.GetUninitializedObject(typeof(Group));
        group.Id = id;

        return group;
    }
}
