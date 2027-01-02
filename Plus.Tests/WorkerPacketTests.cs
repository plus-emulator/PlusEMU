using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Plus.Communication.Flash;
using Plus.Communication.Packets;
using Plus.Communication.Packets.Incoming;
using Plus.Communication.Packets.Incoming.Handshake;
using Plus.Communication.Revisions;
using Plus.Communication.Worker;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Users.Authentication;
using Plus.Plugin.Protocol;
using Plus.Tests.Plugins;
using Xunit;

namespace Plus.Tests;

public sealed class WorkerPacketTests
{
    [Fact]
    public async Task AThrowingPacketHandlerLeavesTheNextPacketOnTheSameConnection()
    {
        var next = new TaskCompletionSource<GameClient>(TaskCreationOptions.RunContinuationsAsynchronously);
        var login = CatalogSnapshotTestSupport.Proxy<ISsoLoginService>((_, args) =>
        {
            if ((string)args[1]! == "bad") {
                throw new InvalidOperationException("handler failed");
            }

            next.SetResult((GameClient)args[0]!);

            return Task.CompletedTask;
        });
        using var link = new FrameConnectionTests.Link(4096);
        using var packets = new PacketManager([new SSOTicketEvent(login)], TestLogging.For<PacketManager>());
        var logger = new MalformedPacketTests.RecordingLogger<GameClient>(LogLevel.Error);
        var server = new WorkerServer(link.Left, packets, new RevisionsCache(), new FlashPacketFactory(), logger, login, null!, new(false, []), null!);
        var id = Guid.NewGuid();
        var open = new OpenClient("127.0.0.1", true, true, false, null);
        Send(new(Operation.Open, id, Data: JsonSerializer.SerializeToUtf8Bytes(open)));
        Send(new(Operation.Packet, id, ClientPacketHeader.SSOTicketEvent, HabbiconTestSupport.Incoming("bad").Buffer));
        await logger.FirstEntry.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Contains(ClientPacketHeader.SSOTicketEvent.ToString(), Assert.Single(logger.Entries).Message);
        Send(new(Operation.Packet, id, ClientPacketHeader.SSOTicketEvent, HabbiconTestSupport.Incoming("good").Buffer));
        var client = await next.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(id, client.Id);
        Assert.False(client.Closed.IsCancellationRequested);

        void Send(GameMessage message) => server.OnFrame(MessageKind.Game, WireCodec.Encode(message));
    }

    [Fact]
    public void AFullRoomCanQueueMoreThanThirtyTwoMiB()
    {
        using var pipe = GameMessage.Connect(Stream.Null, Stream.Null);
        var packet = new GameMessage(Operation.Packet, Data: new byte[1024 * 1024]);

        for (var i = 0; i < 33; i++) {
            Assert.True(pipe.Send(packet));
        }
    }

    [Fact]
    public void AHostDebuggerSuppressesTheStuckRoomReport()
    {
        using var link = new FrameConnectionTests.Link(4096);
        var rooms = CatalogSnapshotTestSupport.Proxy<IRoomManager>((_, args) =>
        {
            ((Action<uint?>)args[0]!)(42);

            return null;
        });
        var server = new WorkerServer(link.Left, null!, null!, null!, TestLogging.GameClient, null!, rooms, new(false, []), null!);
        server.OnFrame(MessageKind.Game, WireCodec.Encode(new GameMessage(Operation.CheckHealth, Number: 1)));
        var answer = WireCodec.Decode<GameMessage>(link.RightReceived.Take(TestTimeouts.Token()).Body);
        Assert.Equal(Operation.Healthy, answer.Kind);
    }

    [Fact]
    public async Task PendingResumesAreBoundedAndDoNotDelayNewLogins()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var joined = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = 0;
        var done = 0;

        async Task Resume()
        {
            Interlocked.Increment(ref started);
            await release.Task;

            if (Interlocked.Increment(ref done) == 64) {
                finished.SetResult();
            }
        }

        var login = CatalogSnapshotTestSupport.Proxy<ISsoLoginService>((method, _) =>
        {
            if (method == nameof(ISsoLoginService.Resume)) {
                return Resume();
            }

            joined.SetResult();

            return Task.CompletedTask;
        });
        using var link = new FrameConnectionTests.Link(4096);
        using var packets = new PacketManager([new SSOTicketEvent(login)], NullLogger<PacketManager>.Instance);
        var server = new WorkerServer(link.Left, packets, new RevisionsCache(), new FlashPacketFactory(), TestLogging.GameClient, login, null!, new(true, []), null!);

        void Send(GameMessage message) => server.OnFrame(MessageKind.Game, WireCodec.Encode(message));

        try {
            for (var i = 1; i <= 64; i++) {
                var state = JsonSerializer.SerializeToUtf8Bytes(new { UserId = i, MachineId = "", RoomId = 42 });
                var open = new OpenClient("127.0.0.1", true, true, false, state);
                Send(new(Operation.Open, Guid.NewGuid(), Data: JsonSerializer.SerializeToUtf8Bytes(open)));
            }

            await PluginHarness.Until(() => Volatile.Read(ref started) >= 4, "resumes started");
            var fresh = Guid.NewGuid();
            Send(new(Operation.Open, fresh, Data: JsonSerializer.SerializeToUtf8Bytes(new OpenClient("127.0.0.1", true, true, false, null))));
            Send(new(Operation.Packet, fresh, ClientPacketHeader.SSOTicketEvent, HabbiconTestSupport.Incoming("fresh-login").Buffer));
            await joined.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(4, Volatile.Read(ref started));
        }
        finally {
            release.SetResult();
        }

        await finished.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public void DebuggingEitherProcessSuspendsTheHealthDeadline(bool host, bool worker, bool expired)
    {
        Assert.False(WorkerSupervisor.MissedCheck(45, host, worker));
        Assert.Equal(expired, WorkerSupervisor.MissedCheck(46, host, worker));
    }

    [Theory]
    [InlineData(30)]
    [InlineData(45)]
    [InlineData(60)]
    public async Task ALoginCannotWaitForAnUnavailableWorkerForever(int firstCheck)
    {
        using var handshake = new PacketManager([], NullLogger<PacketManager>.Instance);
        var gateway = new GameGateway(handshake, NullLogger<GameGateway>.Instance);
        var client = Client();
        var clock = new FakeTimeProvider();
        client.StartLoginDeadline(clock);
        await gateway.TryExecutePacket(client, ClientPacketHeader.SSOTicketEvent, HabbiconTestSupport.Incoming("data"));
        clock.Advance(TimeSpan.FromSeconds(firstCheck));

        if (firstCheck < 60) {
            Assert.False(client.Closed.IsCancellationRequested);
            clock.Advance(TimeSpan.FromSeconds(60 - firstCheck));
        }

        Assert.True(client.Closed.IsCancellationRequested);
    }

    [Fact]
    public async Task LoginTrafficIsBoundedWhileTheWorkerIsUnavailable()
    {
        using var handshake = new PacketManager([], NullLogger<PacketManager>.Instance);
        var gateway = new GameGateway(handshake, NullLogger<GameGateway>.Instance);
        var client = Client();
        using var stream = PlusMemoryStream.GetStream();
        var packet = new FlashIncomingPacket(stream) { Buffer = new byte[GameClient.ReceiveBufferLimit / 8] };

        for (var i = 0; i < 8; i++) {
            await gateway.TryExecutePacket(client, ClientPacketHeader.UniqueIdEvent, packet);
        }

        Assert.False(client.Closed.IsCancellationRequested);
        await gateway.TryExecutePacket(client, ClientPacketHeader.SSOTicketEvent, packet);
        Assert.True(client.Closed.IsCancellationRequested);
    }

    [Fact]
    public async Task GamePacketsOnlyReachTheWorkerAfterTheTicket()
    {
        using var link = new FrameConnectionTests.Link(4096);
        using var handshake = new PacketManager([], NullLogger<PacketManager>.Instance);
        var gateway = new GameGateway(handshake, NullLogger<GameGateway>.Instance);
        var client = Client();
        client.RemoteAddress = new(IPAddress.Loopback, false);
        gateway.Ready(link.Left, false);
        await Send(ClientPacketHeader.UniqueIdEvent);
        Assert.Equal(Operation.Open, Receive().Kind);
        gateway.Deliver(link.Left, new(Operation.Open, client.Id));
        await Send(ClientPacketHeader.InfoRetrieveEvent);
        await Send(ClientPacketHeader.PongEvent);
        await Send(ClientPacketHeader.SSOTicketEvent);
        await Send(ClientPacketHeader.InfoRetrieveEvent);
        Assert.Equal(ClientPacketHeader.UniqueIdEvent, Receive().Number);
        Assert.Equal(ClientPacketHeader.PongEvent, Receive().Number);
        Assert.Equal(ClientPacketHeader.SSOTicketEvent, Receive().Number);
        Assert.Equal(ClientPacketHeader.InfoRetrieveEvent, Receive().Number);

        Task Send(uint header) => gateway.TryExecutePacket(client, header, HabbiconTestSupport.Incoming("data"));
        GameMessage Receive() => WireCodec.Decode<GameMessage>(link.RightReceived.Take(TestTimeouts.Token()).Body);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EveryWorkerLearnsThatTheClientIsOlder(bool isOlder)
    {
        using var link = new FrameConnectionTests.Link(4096);
        using var back = new FrameConnectionTests.Link(4096);
        using var handshake = new PacketManager([], NullLogger<PacketManager>.Instance);
        var gateway = new GameGateway(handshake, NullLogger<GameGateway>.Instance);
        var client = Client();
        client.IsOlderClient = isOlder;
        client.RemoteAddress = new(IPAddress.Loopback, false);
        gateway.Ready(link.Left, false);
        await gateway.TryExecutePacket(client, ClientPacketHeader.UniqueIdEvent, HabbiconTestSupport.Incoming("data"));
        var open = WireCodec.Decode<GameMessage>(link.RightReceived.Take(TestTimeouts.Token()).Body);
        var joined = new TaskCompletionSource<GameClient>(TaskCreationOptions.RunContinuationsAsynchronously);
        var login = CatalogSnapshotTestSupport.Proxy<ISsoLoginService>((_, args) =>
        {
            joined.SetResult((GameClient)args[0]!);

            return Task.CompletedTask;
        });
        using var packets = new PacketManager([new SSOTicketEvent(login)], NullLogger<PacketManager>.Instance);
        var server = new WorkerServer(back.Left, packets, new RevisionsCache(), new FlashPacketFactory(), TestLogging.GameClient, login, null!, new(false, []), null!);

        server.OnFrame(MessageKind.Game, WireCodec.Encode(open));
        server.OnFrame(MessageKind.Game, WireCodec.Encode(new GameMessage(Operation.Packet, client.Id, ClientPacketHeader.SSOTicketEvent, HabbiconTestSupport.Incoming("ticket").Buffer)));

        Assert.Equal(isOlder, (await joined.Task.WaitAsync(TimeSpan.FromSeconds(5))).IsOlderClient);
    }

    [Fact]
    public async Task LoginWaitsForTheWorkerToAcceptTheConnection()
    {
        using var dying = new FrameConnectionTests.Link(4096);
        using var next = new FrameConnectionTests.Link(4096);
        using var handshake = new PacketManager([], NullLogger<PacketManager>.Instance);
        var gateway = new GameGateway(handshake, NullLogger<GameGateway>.Instance);
        var client = Client();
        var clock = new FakeTimeProvider();
        client.StartLoginDeadline(clock);
        client.RemoteAddress = new(IPAddress.Loopback, false);
        gateway.Ready(dying.Left, false);
        await Send(ClientPacketHeader.UniqueIdEvent);
        await Send(ClientPacketHeader.SSOTicketEvent);
        gateway.Unavailable(dying.Left);
        clock.Advance(GameClient.LoginDeadline);
        Assert.False(client.Closed.IsCancellationRequested);
        await Send(ClientPacketHeader.LatencyPingRequestEvent);
        gateway.Ready(next.Left, false);
        Assert.Equal(Operation.Open, Receive().Kind);
        gateway.Deliver(dying.Left, new GameMessage(Operation.Close, client.Id));
        gateway.Deliver(dying.Left, new GameMessage(Operation.Resume, client.Id));
        Assert.False(client.Closed.IsCancellationRequested);
        Assert.False(client.IsAuthenticated);
        gateway.Deliver(next.Left, new GameMessage(Operation.Open, client.Id));
        await Send(ClientPacketHeader.InfoRetrieveEvent);
        Assert.Equal(ClientPacketHeader.UniqueIdEvent, Receive().Number);
        Assert.Equal(ClientPacketHeader.SSOTicketEvent, Receive().Number);
        Assert.Equal(ClientPacketHeader.InfoRetrieveEvent, Receive().Number);
        gateway.Unavailable(next.Left);
        Assert.True(client.Closed.IsCancellationRequested);

        Task Send(uint header) => gateway.TryExecutePacket(client, header, HabbiconTestSupport.Incoming("data"));
        GameMessage Receive() => WireCodec.Decode<GameMessage>(next.RightReceived.Take(TestTimeouts.Token()).Body);
    }

    [Fact]
    public async Task ABlockedHandlerOnlyDelaysItsOwnConnection()
    {
        var slow = Client();
        var fast = Client();
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var next = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var other = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var limit = TimeSpan.FromSeconds(10);

        try {
            await Task.Run(() =>
            {
                slow.QueuePacket(1, () =>
                {
                    entered.SetResult();
                    release.Wait();

                    return Task.CompletedTask;
                });
                slow.QueuePacket(1, () => { next.SetResult(); return Task.CompletedTask; });
                fast.QueuePacket(1, () => { other.SetResult(); return Task.CompletedTask; });
            }).WaitAsync(limit);
            await Task.WhenAll(entered.Task, other.Task).WaitAsync(limit);
            Assert.False(next.Task.IsCompleted);
            Assert.True(slow.TryPing(0));
        }
        finally {
            release.Set();
        }

        await next.Task.WaitAsync(limit);
    }

    [Fact]
    public void TheWorkerBoundsQueuedPacketsOfABlockedConnection()
    {
        var client = Client();
        var pause = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        try {
            for (var i = 0; i < 5; i++) {
                client.QueuePacket(490000, () => pause.Task);
            }

            Assert.True(client.Closed.IsCancellationRequested);
        }
        finally {
            pause.SetResult();
        }
    }

    private static FlashGameClient Client() => new(TestGameServer.Instance, new FlashPacketFactory(), NullLogger<GameClient>.Instance);
}
