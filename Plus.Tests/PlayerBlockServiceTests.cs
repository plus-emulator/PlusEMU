using System.Buffers.Binary;
using System.Data;
using Dapper;
using MySqlConnector;
using Plus.Communication.Flash;
using Plus.Communication.Packets.Incoming.Users;
using Plus.Communication.Packets.Outgoing;
using Plus.Database;
using Plus.HabboHotel.Friends;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Groups;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Rooms.Trading;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.Authentication;
using Plus.HabboHotel.Users.Blocks;
using Plus.HabboHotel.Users.Messenger;
using Xunit;

namespace Plus.Tests;

public sealed class PlayerBlockServiceTests
{
    [Fact]
    public async Task HandlersDecodeAndAwaitOnlyTheService()
    {
        var service = new RecordingService();
        await new BlockListInitEvent(service).Parse(null!, HabbiconTestSupport.Incoming());
        await new BlockUserEvent(service).Parse(null!, HabbiconTestSupport.Incoming(5));
        await new UnblockUserEvent(service).Parse(null!, HabbiconTestSupport.Incoming(6));
        Assert.Equal(new[] { "list", "block 5", "unblock 6" }, service.Calls);
    }

    [Fact]
    public async Task LoginKeepsBothDirectionsInMemoryAndTheListNeedsNoQuery()
    {
        var f = new Fixture();
        f.Store.Stored = new([7, 3], [9]);
        await new LoadUserBlocksTask(f.Store).Load(f.Client.GetHabbo());
        Assert.Equal([3, 7], f.Client.GetHabbo().Blocks.Blocked.Order());
        Assert.Equal([9], f.Client.GetHabbo().Blocks.BlockedBy);
        Assert.Equal([1], f.Store.Reads);

        await f.Service.SendBlockList(f.Client);
        var (header, payload) = Assert.Single(f.Sent);
        Assert.Equal(ServerPacketHeader.BlockListComposer, header);
        var packet = new FlashIncomingPacket { Buffer = payload };
        Assert.Equal((2, 3, 7), (packet.ReadInt(), packet.ReadInt(), packet.ReadInt()));
        Assert.False(packet.HasDataRemaining());
        Assert.Equal([1], f.Store.Reads);
    }

    [Fact]
    public async Task EmptyBlockListSendsZero()
    {
        var f = new Fixture();
        await f.Service.SendBlockList(f.Client);
        var packet = new FlashIncomingPacket { Buffer = Assert.Single(f.Sent).Payload };
        Assert.Equal(0, packet.ReadInt());
        Assert.False(packet.HasDataRemaining());
    }

    [Fact]
    public async Task ABlockIsSavedThenKnownToBothUsersThenEndsWhatTheyShare()
    {
        var f = new Fixture();
        var target = f.Online(2);
        f.Store.BeforeWrite = () =>
        {
            Assert.Empty(f.Sent);
            Assert.Empty(f.Client.GetHabbo().Blocks.Blocked);
        };
        f.OnConsequence = () =>
        {
            Assert.True(BlockPolicy.RefusesRoom(target, 1));
            Assert.Equal(FriendRequestError.BlockedBySender, BlockPolicy.RefusesFriendRequest(f.Client.GetHabbo(), 2));
        };

        await f.Service.Block(f.Client, 2);

        AssertUpdate(Assert.Single(f.Sent), BlockUpdate.Blocked, 2);
        Assert.Equal([(1, 2, true)], f.Store.Writes);
        Assert.Equal(["sever 1 2", "invitations 1 2", "trade 1 2"], f.Calls);
    }

    [Fact]
    public async Task AnUnblockAllowsEverythingAgainAndEndsNothing()
    {
        var f = new Fixture();
        var target = f.Online(2);
        await f.Service.Block(f.Client, 2);
        f.Sent.Clear();
        f.Calls.Clear();

        await f.Service.Unblock(f.Client, 2);

        AssertUpdate(Assert.Single(f.Sent), BlockUpdate.Unblocked, 2);
        Assert.Equal((1, 2, false), f.Store.Writes[^1]);
        Assert.Empty(f.Client.GetHabbo().Blocks.Blocked);
        Assert.Empty(target.Blocks.BlockedBy);
        Assert.Empty(f.Calls);
    }

    [Fact]
    public async Task ABlockOfAnOfflineUserStillEndsTheFriendship()
    {
        var f = new Fixture();

        await f.Service.Block(f.Client, 2);

        Assert.Equal([2], f.Client.GetHabbo().Blocks.Blocked);
        Assert.Contains("sever 1 2", f.Calls);
    }

    [Fact]
    public async Task OnlyAUserWhoLosesARequestGetsTheRequestListAgain()
    {
        var f = new Fixture();
        var target = f.Online(2);
        f.Client.GetHabbo().Messenger = new([], new() { [2] = new() { FromId = 2, ToId = 1 } }, [], TimeProvider.System);
        target.Messenger = new([], [], [1], TimeProvider.System);

        await f.Service.Block(f.Client, 2);

        Assert.Equal(["sever 1 2", "requests 1", "invitations 1 2", "trade 1 2"], f.Calls);
    }

    [Fact]
    public async Task BlockingYourselfOrAMissingUserChangesNothing()
    {
        var f = new Fixture();
        await f.Service.Block(f.Client, 1);
        await f.Service.Unblock(f.Client, 1);
        Assert.Empty(f.Store.Writes);
        f.Store.Refused = true;
        await f.Service.Block(f.Client, 99);
        Assert.Empty(f.Sent);
        Assert.Empty(f.Calls);
        Assert.Empty(f.Client.GetHabbo().Blocks.Blocked);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AskingForTheStateThatIsAlreadyThereDoesNothing(bool blocked)
    {
        var f = new Fixture();
        f.Client.GetHabbo().Blocks = blocked ? new([2], []) : PlayerBlocks.None;

        await (blocked ? f.Service.Block(f.Client, 2) : f.Service.Unblock(f.Client, 2));

        Assert.Empty(f.Store.Writes);
        Assert.Empty(f.Sent);
        Assert.Empty(f.Calls);
    }

    [Fact]
    public async Task AFullBlockListTakesNoMoreUsersButStillLetsOneGo()
    {
        var f = new Fixture();
        f.Client.GetHabbo().Blocks = new(Enumerable.Range(1001, PlayerBlockService.MostBlocked - 1), []);
        await f.Service.Block(f.Client, 2);
        Assert.Equal([(1, 2, true)], f.Store.Writes);
        f.Sent.Clear();
        f.Calls.Clear();

        await f.Service.Block(f.Client, 3);

        Assert.Single(f.Store.Writes);
        Assert.Empty(f.Sent);
        Assert.Empty(f.Calls);

        await f.Service.Unblock(f.Client, 2);
        await f.Service.Block(f.Client, 3);

        Assert.Equal([(1, 2, true), (1, 2, false), (1, 3, true)], f.Store.Writes);
    }

    [Fact]
    public async Task AModeratorCannotBeBlockedButAnOldBlockCanBeTakenBack()
    {
        var f = new Fixture();
        f.Staff.Add(2);

        await f.Service.Block(f.Client, 2);

        Assert.Empty(f.Store.Writes);
        Assert.Empty(f.Sent);
        Assert.Empty(f.Calls);

        f.Client.GetHabbo().Blocks = new([2], []);
        await f.Service.Unblock(f.Client, 2);
        Assert.Equal([(1, 2, false)], f.Store.Writes);
    }

    [Fact]
    public async Task AFailedSaveChangesNothing()
    {
        var f = new Fixture();
        f.Store.BeforeWrite = () => throw new InvalidOperationException("forced store failure");
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Service.Block(f.Client, 2));
        Assert.Empty(f.Sent);
        Assert.Empty(f.Calls);
        Assert.Empty(f.Client.GetHabbo().Blocks.Blocked);
    }

    [RoomComponentDatabaseFact]
    public async Task ProductionStoreKeepsOneRowPerBlockAndFollowsTheUsers()
    {
        var root = Environment.GetEnvironmentVariable("ROOM_COMPONENT_DATABASE")!;
        using var server = new MySqlConnection(root);
        server.Open();
        var schema = "user_blocks_" + Guid.NewGuid().ToString("N");
        server.Execute($"CREATE DATABASE `{schema}` CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci");

        try {
            var connectionString = new MySqlConnectionStringBuilder(root) { Database = schema }.ConnectionString;
            using var connection = new MySqlConnection(connectionString);
            connection.Open();
            connection.Execute("CREATE TABLE users(id INT(11) NOT NULL PRIMARY KEY) ENGINE=InnoDB; INSERT INTO users VALUES(1),(2),(3)");
            var migration = File.ReadAllText(HabbiconPacketTests.Repo("Database/Migrations/212_UserBlocks.sql"));
            connection.Execute(migration);
            connection.Execute(migration);
            var store = new PlayerBlockStore(new ProbeDatabase(connectionString));

            Assert.Empty((await store.Load(1)).Blocked);
            await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => store.SetBlocked(1, 3, true)));
            Assert.True(await store.SetBlocked(1, 2, true));
            Assert.False(await store.SetBlocked(1, 99, true));
            Assert.True(await store.SetBlocked(3, 1, true));
            var loaded = await store.Load(1);
            Assert.Equal([2, 3], loaded.Blocked.Order());
            Assert.Equal([3], loaded.BlockedBy);
            Assert.Equal([1], (await store.Load(2)).BlockedBy);

            Assert.True(await store.SetBlocked(1, 3, false));
            Assert.True(await store.SetBlocked(1, 3, false));
            Assert.Equal([2], (await store.Load(1)).Blocked);

            connection.Execute("DELETE FROM users WHERE id = 2");
            Assert.Empty((await store.Load(1)).Blocked);
        }
        finally {
            server.Execute($"DROP DATABASE `{schema}`");
        }
    }

    private static void AssertUpdate((uint Header, byte[] Payload) sent, BlockUpdate update, int userId)
    {
        Assert.Equal(ServerPacketHeader.BlockUserUpdateComposer, sent.Header);
        var packet = new FlashIncomingPacket { Buffer = sent.Payload };
        Assert.Equal((int)update, packet.ReadInt());
        Assert.Equal(userId, packet.ReadInt());
        Assert.False(packet.HasDataRemaining());
    }

    private sealed class Fixture
    {
        public readonly FlashGameClient Client;
        public readonly List<(uint Header, byte[] Payload)> Sent;
        public readonly RecordingStore Store = new();
        public readonly PlayerBlockService Service;
        public readonly List<string> Calls = [];
        public readonly HashSet<int> Staff = [];
        public Action OnConsequence = () => { };
        private readonly Dictionary<int, GameClient> _online = [];

        public Fixture()
        {
            (Client, Sent) = HabbiconTestSupport.Client(new Habbo { Id = 1, Username = "actor" });
            var sent = Sent;
            Client.SendCallback = args =>
            {
                var bytes = args.MemoryBuffer.Span.Slice(args.Offset, args.Count).ToArray();
                sent.Add((BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(4, 2)), bytes[6..]));

                return true;
            };
            var clients = CatalogSnapshotTestSupport.Proxy<IGameClientManager>((method, args) => method == nameof(IGameClientManager.GetClientByUserId)
                ? _online.GetValueOrDefault((int)args[0]!) : throw new InvalidOperationException(method));
            Service = new PlayerBlockService(Store, new AccountSessionGate(), clients,
                CatalogSnapshotTestSupport.Proxy<IMessengerFriendMutationService>((_, args) => Record($"sever {((Habbo)args[0]!).Id} {args[1]}", Task.CompletedTask)),
                CatalogSnapshotTestSupport.Proxy<IMessengerPresentationService>((_, args) => Record($"requests {((GameClient)args[0]!).GetHabbo().Id}")),
                CatalogSnapshotTestSupport.Proxy<IGroupInvitationService>((_, args) => Record($"invitations {args[0]} {args[1]}")),
                CatalogSnapshotTestSupport.Proxy<ITradeRequestService>((_, args) => Record($"trade {((GameClient)args[0]!).GetHabbo().Id} {args[1]}")),
                CatalogSnapshotTestSupport.Proxy<IAccessControl>((method, args) => method == nameof(IAccessControl.Can)
                    ? (string)args[1]! == PermissionKeys.ModerationTool && Staff.Contains((int)args[0]!) : throw new InvalidOperationException(method)));
        }

        public Habbo Online(int userId)
        {
            var habbo = new Habbo { Id = userId, Username = "user" + userId };
            _online[userId] = HabbiconTestSupport.Client(habbo).Client;

            return habbo;
        }

        private object? Record(string call, object? result = null)
        {
            OnConsequence();
            Calls.Add(call);

            return result;
        }
    }

    private sealed class RecordingStore : IPlayerBlockStore
    {
        public PlayerBlocks Stored = PlayerBlocks.None;
        public List<int> Reads = [];
        public List<(int, int, bool)> Writes = [];
        public Action BeforeWrite = () => { };
        public bool Refused;

        public Task<PlayerBlocks> Load(int userId)
        {
            Reads.Add(userId);

            return Task.FromResult(Stored);
        }

        public Task<bool> SetBlocked(int userId, int blockedId, bool blocked)
        {
            BeforeWrite();
            Writes.Add((userId, blockedId, blocked));

            return Task.FromResult(!Refused);
        }
    }

    private sealed class RecordingService : IPlayerBlockService
    {
        public List<string> Calls = [];

        public Task SendBlockList(GameClient session)
        {
            Calls.Add("list");

            return Task.CompletedTask;
        }

        public Task Block(GameClient session, int userId)
        {
            Calls.Add("block " + userId);

            return Task.CompletedTask;
        }

        public Task Unblock(GameClient session, int userId)
        {
            Calls.Add("unblock " + userId);

            return Task.CompletedTask;
        }
    }

    private sealed class ProbeDatabase(string connectionString) : IDatabase
    {
        public bool IsConnected() => true;
        public IDbConnection Connection() => new MySqlConnection(connectionString);
    }
}
