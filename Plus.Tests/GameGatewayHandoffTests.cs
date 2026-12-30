using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Plus.Communication.Flash;
using Plus.Communication.Nitro;
using Plus.Communication.Packets;
using Plus.Communication.Packets.Incoming;
using Plus.Communication.Revisions;
using Plus.Communication.Worker;
using Plus.Plugin.Protocol;
using Plus.Tests.Plugins;
using Xunit;

namespace Plus.Tests;

public sealed class GameGatewayHandoffTests
{
    [Fact]
    public async Task OnlyFlashConnectionsOpenAsFlashOnTheWorker()
    {
        using var worker = new FrameConnectionTests.Link(4096);
        using var handshake = new PacketManager([], NullLogger<PacketManager>.Instance);
        var gateway = new GameGateway(handshake, NullLogger<GameGateway>.Instance);
        var packets = new FlashPacketFactory();
        var revisions = new RevisionsCache();
        var nitroOptions = Options.Create(new NitroServerConfiguration());
        using var flash = new FlashServer(Options.Create(new FlashServerConfiguration()),
            new FlashClientFactory(packets, revisions, TestLogging.GameClient, TimeProvider.System), gateway, TestLogging.For<FlashServer>());
        using var nitro = new NitroServer(nitroOptions,
            new NitroClientFactory(packets, revisions, TestLogging.GameClient, TimeProvider.System), gateway, TestLogging.For<NitroServer>());
        using var kestrel = new KestrelNitroServer(nitroOptions, packets, revisions, gateway, TestLogging.Factory, TimeProvider.System);
        gateway.Ready(worker.Left, false);

        Assert.True(await OpensAsFlash(flash));
        Assert.False(await OpensAsFlash(nitro));
        Assert.False(await OpensAsFlash(kestrel));

        async Task<bool> OpensAsFlash(IGameServer server)
        {
            var client = new FlashGameClient(server, packets, TestLogging.GameClient)
            {
                Id = Guid.NewGuid(),
                RemoteAddress = new(IPAddress.Loopback, false)
            };
            await server.PacketReceived(client, ClientPacketHeader.UniqueIdEvent, HabbiconTestSupport.Incoming("data"));
            var message = Receive(worker);
            Assert.Equal(Operation.Open, message.Kind);
            Assert.Equal(client.Id, message.Client);

            return Assert.IsType<OpenClient>(JsonSerializer.Deserialize<OpenClient>(message.Data.Span)).Flash;
        }
    }

    [Fact]
    public async Task OnlyTheCurrentWorkerCanAcceptAHeldLogin()
    {
        using var first = new FrameConnectionTests.Link(4096);
        using var next = new FrameConnectionTests.Link(4096);
        using var handshake = new PacketManager([], NullLogger<PacketManager>.Instance);
        var gateway = new GameGateway(handshake, NullLogger<GameGateway>.Instance);
        var client = Client();

        gateway.Ready(first.Left, false);
        await Send(ClientPacketHeader.UniqueIdEvent);
        Assert.Equal(Operation.Open, Receive(first).Kind);
        gateway.Unavailable(first.Left);
        gateway.Ready(next.Left, false);
        Assert.Equal(Operation.Open, Receive(next).Kind);
        gateway.Deliver(first.Left, new(Operation.Open, client.Id));
        await Send(ClientPacketHeader.LatencyPingRequestEvent);
        await Send(ClientPacketHeader.SSOTicketEvent);
        gateway.Deliver(next.Left, new(Operation.Open, client.Id));
        await Send(ClientPacketHeader.InfoRetrieveEvent);

        Assert.Equal(ClientPacketHeader.UniqueIdEvent, Receive(next).Number);
        Assert.Equal(ClientPacketHeader.SSOTicketEvent, Receive(next).Number);
        Assert.Equal(ClientPacketHeader.InfoRetrieveEvent, Receive(next).Number);

        Task Send(uint header) => gateway.TryExecutePacket(client, header, HabbiconTestSupport.Incoming("data"));
    }

    [Fact]
    public async Task AClosedWorkerCannotTakeBackASessionOrReplaceItsLastRoom()
    {
        using var first = new FrameConnectionTests.Link(4096);
        using var next = new FrameConnectionTests.Link(4096);
        using var handshake = new PacketManager([], NullLogger<PacketManager>.Instance);
        var gateway = new GameGateway(handshake, NullLogger<GameGateway>.Instance);
        var client = Client();
        var delivered = new List<byte>();
        client.SendCallback = args =>
        {
            delivered.Add(args.MemoryBuffer.Span[0]);

            return false;
        };

        gateway.Ready(first.Left, false);
        await gateway.TryExecutePacket(client, ClientPacketHeader.UniqueIdEvent, HabbiconTestSupport.Incoming("data"));
        Assert.Equal(Operation.Open, Receive(first).Kind);
        gateway.Deliver(first.Left, new(Operation.Open, client.Id));
        Assert.Equal(ClientPacketHeader.UniqueIdEvent, Receive(first).Number);
        gateway.Deliver(first.Left, new(Operation.Resume, client.Id, Data: State(7)));
        gateway.Unavailable(first.Left);
        gateway.Ready(next.Left, false);
        Assert.Equal(7, ReopenedRoom(next));
        gateway.Deliver(next.Left, new(Operation.Resume, client.Id, Data: State(9)));
        gateway.Deliver(first.Left, new(Operation.Identity, client.Id, Data: State(13)));
        gateway.Deliver(first.Left, new(Operation.Packet, client.Id, Data: new byte[] { 1 }));
        first.Left.Dispose();
        gateway.Ready(first.Left, false);
        gateway.Unavailable(first.Left);
        gateway.Deliver(next.Left, new(Operation.Packet, client.Id, Data: new byte[] { 2 }));

        Assert.Equal((byte)2, Assert.Single(delivered));
        Assert.True(client.IsAuthenticated);
        gateway.Unavailable(next.Left);
        using var last = new FrameConnectionTests.Link(4096);
        gateway.Ready(last.Left, false);
        Assert.Equal(9, ReopenedRoom(last));

        static byte[] State(int room) => JsonSerializer.SerializeToUtf8Bytes(new { RoomId = room });

        static int ReopenedRoom(FrameConnectionTests.Link link)
        {
            var message = Receive(link);
            Assert.Equal(Operation.Open, message.Kind);
            var open = JsonSerializer.Deserialize<OpenClient>(message.Data.Span);
            using var state = JsonDocument.Parse(open!.State!.Value);

            return state.RootElement.GetProperty("RoomId").GetInt32();
        }
    }

    [Fact]
    public async Task AWorkerReplacedJustBeforeTheSocketSendCannotDeliverItsPacket()
    {
        using var first = new FrameConnectionTests.Link(4096);
        using var next = new FrameConnectionTests.Link(4096);
        using var handshake = new PacketManager([], NullLogger<PacketManager>.Instance);
        var gateway = new GameGateway(handshake, NullLogger<GameGateway>.Instance);
        var client = Client();
        var delivered = new List<byte>();
        client.SendCallback = args =>
        {
            delivered.Add(args.MemoryBuffer.Span[0]);

            return false;
        };

        gateway.Ready(first.Left, false);
        await gateway.TryExecutePacket(client, ClientPacketHeader.UniqueIdEvent, HabbiconTestSupport.Incoming("data"));
        Assert.Equal(Operation.Open, Receive(first).Kind);
        client.BeforeSend = () =>
        {
            gateway.Unavailable(first.Left);
            gateway.Ready(next.Left, false);
        };

        gateway.Deliver(first.Left, new(Operation.Packet, client.Id, Data: new byte[] { 1 }));
        Assert.Equal(Operation.Open, Receive(next).Kind);
        gateway.Deliver(next.Left, new(Operation.Packet, client.Id, Data: new byte[] { 2 }));

        Assert.Equal((byte)2, Assert.Single(delivered));
    }

    private static HandoffClient Client() => new() { Id = Guid.NewGuid(), RemoteAddress = new(IPAddress.Loopback, false) };

    private static GameMessage Receive(FrameConnectionTests.Link link) =>
        WireCodec.Decode<GameMessage>(link.RightReceived.Take(TestTimeouts.Token()).Body);

    private sealed class HandoffClient() : FlashGameClient(TestGameServer.Instance, new FlashPacketFactory(), TestLogging.GameClient)
    {
        internal Action? BeforeSend { get; set; }

        protected override bool SupportsLegacyCrypto
        {
            get
            {
                var beforeSend = BeforeSend;
                BeforeSend = null;
                beforeSend?.Invoke();

                return base.SupportsLegacyCrypto;
            }
        }
    }
}
