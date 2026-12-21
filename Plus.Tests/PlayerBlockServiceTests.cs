using System.Buffers.Binary;
using System.Data;
using Dapper;
using MySqlConnector;
using Plus.Communication.Flash;
using Plus.Communication.Packets.Incoming.Users;
using Plus.Communication.Packets.Outgoing;
using Plus.Database;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.Blocks;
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
    public async Task BlockListSendsTheStoredIdsInOrder()
    {
        var f = new Fixture();
        f.Store.Blocked = [3, 7];
        await f.Service.SendBlockList(f.Client);
        var (header, payload) = Assert.Single(f.Sent);
        Assert.Equal(ServerPacketHeader.BlockListComposer, header);
        var packet = new FlashIncomingPacket { Buffer = payload };
        Assert.Equal(2, packet.ReadInt());
        Assert.Equal(3, packet.ReadInt());
        Assert.Equal(7, packet.ReadInt());
        Assert.False(packet.HasDataRemaining());
        Assert.Equal(new[] { 1 }, f.Store.Reads);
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
    public async Task BlockAndUnblockSaveBeforeTheUpdate()
    {
        var f = new Fixture();
        f.Store.BeforeWrite = () => Assert.Empty(f.Sent);
        await f.Service.Block(f.Client, 2);
        AssertUpdate(Assert.Single(f.Sent), BlockUpdate.Blocked, 2);
        f.Sent.Clear();
        await f.Service.Unblock(f.Client, 2);
        AssertUpdate(Assert.Single(f.Sent), BlockUpdate.Unblocked, 2);
        Assert.Equal(new[] { (1, 2, true), (1, 2, false) }, f.Store.Writes);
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
    }

    [Fact]
    public async Task AFailedSaveSendsNoUpdate()
    {
        var f = new Fixture();
        f.Store.BeforeWrite = () => throw new InvalidOperationException("forced store failure");
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Service.Block(f.Client, 2));
        Assert.Empty(f.Sent);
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

            Assert.Empty(await store.GetBlocked(1));
            await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => store.SetBlocked(1, 3, true)));
            Assert.True(await store.SetBlocked(1, 2, true));
            Assert.False(await store.SetBlocked(1, 99, true));
            Assert.Equal(new[] { 2, 3 }, (await store.GetBlocked(1)).Order());
            Assert.Empty(await store.GetBlocked(2));

            Assert.True(await store.SetBlocked(1, 3, false));
            Assert.True(await store.SetBlocked(1, 3, false));
            Assert.Equal(new[] { 2 }, await store.GetBlocked(1));

            connection.Execute("DELETE FROM users WHERE id = 2");
            Assert.Empty(await store.GetBlocked(1));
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
            Service = new PlayerBlockService(Store);
        }
    }

    private sealed class RecordingStore : IPlayerBlockStore
    {
        public IReadOnlyList<int> Blocked = [];
        public List<int> Reads = [];
        public List<(int, int, bool)> Writes = [];
        public Action BeforeWrite = () => { };
        public bool Refused;

        public Task<IReadOnlyList<int>> GetBlocked(int userId)
        {
            Reads.Add(userId);

            return Task.FromResult(Blocked);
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
