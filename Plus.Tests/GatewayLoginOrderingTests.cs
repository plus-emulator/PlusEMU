using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Plus.Communication.Abstractions;
using Plus.Communication.Flash;
using Plus.Communication.Packets;
using Plus.Communication.Packets.Incoming;
using Plus.Communication.Worker;
using Plus.HabboHotel.GameClients;
using Plus.Plugin.Protocol;
using Plus.Tests.Plugins;
using Xunit;

namespace Plus.Tests;

public sealed class GatewayLoginOrderingTests : IDisposable
{
    private readonly PacketManager _handshake = new([], NullLogger<PacketManager>.Instance);
    private readonly GameGateway _gateway;
    private readonly FlashGameClient _client = new(TestGameServer.Instance, new FlashPacketFactory(), TestLogging.GameClient)
    {
        Id = Guid.NewGuid(),
        RemoteAddress = new(IPAddress.Loopback, false)
    };

    public GatewayLoginOrderingTests() => _gateway = new(_handshake, NullLogger<GameGateway>.Instance);

    public void Dispose() => _handshake.Dispose();

    [Fact]
    public async Task PacketsBehindTheTicketKeepTheirOrderAndRepeatedHeadersUntilAcceptance()
    {
        using var worker = new FrameConnectionTests.Link(4096);
        _gateway.Ready(worker.Left, false);
        await Send(ClientPacketHeader.UniqueIdEvent, "machine");
        Assert.Equal(Operation.Open, Receive(worker).Kind);
        await Send(ClientPacketHeader.SSOTicketEvent, "ticket");
        await Send(ClientPacketHeader.LatencyPingRequestEvent, 17);
        await Send(ClientPacketHeader.LatencyPingRequestEvent, 23);

        // A marker on the same pipe makes an early delivery visible without a timed wait.
        Assert.True(worker.Left.Send(new GameMessage(Operation.CheckHealth)));
        Assert.Equal(Operation.CheckHealth, Receive(worker).Kind);
        Accept(worker);
        _client.Disconnect();

        ExpectPacket(worker, ClientPacketHeader.UniqueIdEvent, "machine");
        ExpectPacket(worker, ClientPacketHeader.SSOTicketEvent, "ticket");
        ExpectPacket(worker, ClientPacketHeader.LatencyPingRequestEvent, 17);
        ExpectPacket(worker, ClientPacketHeader.LatencyPingRequestEvent, 23);
        Assert.Equal(Operation.Close, Receive(worker).Kind);
    }

    [Fact]
    public async Task ReplacementGetsPacketsBehindAnUnsentTicketExceptThoseReceivedDuringDowntime()
    {
        using var first = new FrameConnectionTests.Link(4096);
        using var replacement = new FrameConnectionTests.Link(4096);
        _gateway.Ready(first.Left, false);
        await Send(ClientPacketHeader.UniqueIdEvent, "machine");
        Assert.Equal(Operation.Open, Receive(first).Kind);
        await Send(ClientPacketHeader.SSOTicketEvent, "ticket");
        await Send(ClientPacketHeader.LatencyPingRequestEvent, 17);

        _gateway.Unavailable(first.Left);
        await Send(ClientPacketHeader.LatencyPingRequestEvent, 19);
        _gateway.Ready(replacement.Left, false);
        Assert.Equal(Operation.Open, Receive(replacement).Kind);
        await Send(ClientPacketHeader.LatencyPingRequestEvent, 23);
        Accept(replacement);
        _client.Disconnect();

        ExpectPacket(replacement, ClientPacketHeader.UniqueIdEvent, "machine");
        ExpectPacket(replacement, ClientPacketHeader.SSOTicketEvent, "ticket");
        ExpectPacket(replacement, ClientPacketHeader.LatencyPingRequestEvent, 17);
        ExpectPacket(replacement, ClientPacketHeader.LatencyPingRequestEvent, 23);
        Assert.Equal(Operation.Close, Receive(replacement).Kind);
    }

    [Fact]
    public async Task AReplacementWorkerCanCompleteLoginDuringTheGracePeriod()
    {
        using var first = new FrameConnectionTests.Link(4096);
        using var replacement = new FrameConnectionTests.Link(4096);
        var clock = new FakeTimeProvider();
        _client.StartLoginDeadline(clock);
        _gateway.Ready(first.Left, false);
        await Send(ClientPacketHeader.SSOTicketEvent, "ticket");
        Assert.Equal(Operation.Open, Receive(first).Kind);
        _gateway.Unavailable(first.Left);

        clock.Advance(GameClient.LoginDeadline + TimeSpan.FromSeconds(1));
        Assert.False(_client.Closed.IsCancellationRequested);
        Assert.False(_client.IsAuthenticated);
        _gateway.Ready(replacement.Left, false);
        Assert.Equal(Operation.Open, Receive(replacement).Kind);
        Accept(replacement);
        ExpectPacket(replacement, ClientPacketHeader.SSOTicketEvent, "ticket");
        var state = """{"UserId":7,"MachineId":"machine","RoomId":0}"""u8.ToArray();
        _gateway.Deliver(replacement.Left, new(Operation.Resume, _client.Id, Data: state));

        clock.Advance(GameClient.LoginDeadline);
        Assert.True(_client.IsAuthenticated);
        Assert.False(_client.Closed.IsCancellationRequested);
        await Send(ClientPacketHeader.LatencyPingRequestEvent, 17);
        ExpectPacket(replacement, ClientPacketHeader.LatencyPingRequestEvent, 17);
        _client.Disconnect();
        Assert.Equal(Operation.Close, Receive(replacement).Kind);
    }

    [Fact]
    public async Task ReplacementGetsTheUnconfirmedIdentityBeforeTheTicketButNeverReplaysASentTicket()
    {
        using var first = new FrameConnectionTests.Link(4096);
        using var replacement = new FrameConnectionTests.Link(4096);
        using var last = new FrameConnectionTests.Link(4096);
        _gateway.Ready(first.Left, false);
        await Send(ClientPacketHeader.UniqueIdEvent, "machine");
        Assert.Equal(Operation.Open, Receive(first).Kind);
        Accept(first);
        ExpectPacket(first, ClientPacketHeader.UniqueIdEvent, "machine");

        _gateway.Unavailable(first.Left);
        await Send(ClientPacketHeader.SSOTicketEvent, "ticket");
        await Send(ClientPacketHeader.LatencyPingRequestEvent, 17);
        _gateway.Ready(replacement.Left, false);
        Assert.Equal(Operation.Open, Receive(replacement).Kind);
        Accept(replacement);
        await Send(ClientPacketHeader.LatencyPingRequestEvent, 23);

        ExpectPacket(replacement, ClientPacketHeader.UniqueIdEvent, "machine");
        ExpectPacket(replacement, ClientPacketHeader.SSOTicketEvent, "ticket");
        ExpectPacket(replacement, ClientPacketHeader.LatencyPingRequestEvent, 23);

        _gateway.Deliver(replacement.Left, new(Operation.Identity, _client.Id, Data: "{}"u8.ToArray()));
        _gateway.Unavailable(replacement.Left);
        _gateway.Ready(last.Left, false);
        Assert.Equal(Operation.Open, Receive(last).Kind);
        Accept(last);
        _client.Disconnect();
        Assert.Equal(Operation.Close, Receive(last).Kind);
    }

    [Fact]
    public void ClearingAHeldLoginReturnsItsSharedBudgetExactlyOnce()
    {
        const int capacity = 512;
        var budget = new GameSendBudget(capacity);
        var first = new GatewayLogin(_client.Id, budget);
        var second = new GatewayLogin(Guid.NewGuid(), budget);
        Assert.True(first.Forward(null, ClientPacketHeader.UniqueIdEvent, new byte[128]));
        Assert.True(first.Forward(null, ClientPacketHeader.SSOTicketEvent, new byte[128]));
        Assert.False(second.Forward(null, ClientPacketHeader.UniqueIdEvent, new byte[128]));

        first.Clear();
        first.Clear();
        Assert.True(second.Forward(null, ClientPacketHeader.UniqueIdEvent, new byte[128]));
        AssertAvailable(budget, capacity / 2);
        second.Clear();
        AssertAvailable(budget, capacity);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AcceptanceReleasesTheTicketAndGamePacketsButKeepsTheIdentityUntilConfirmed(bool reopen)
    {
        using var worker = new FrameConnectionTests.Link(4096);
        const int cost = 128 + sizeof(int);
        var budget = new GameSendBudget(3 * cost);
        var login = new GatewayLogin(_client.Id, budget);
        Assert.True(login.Forward(worker.Left, ClientPacketHeader.UniqueIdEvent, HabbiconTestSupport.Incoming(1).Buffer));
        Assert.True(login.Forward(worker.Left, ClientPacketHeader.SSOTicketEvent, HabbiconTestSupport.Incoming(2).Buffer));
        Assert.True(login.Forward(worker.Left, ClientPacketHeader.LatencyPingRequestEvent, HabbiconTestSupport.Incoming(3).Buffer));
        Assert.False(budget.TryReserve(1));

        if (reopen) {
            login.Reopen();
            Assert.True(login.HoldingTicket);
            Assert.False(budget.TryReserve(1));
        }

        login.Accept(worker.Left);
        AssertAvailable(budget, 2 * cost);
        login.ConfirmIdentity();
        AssertAvailable(budget, 3 * cost);
        login.Clear();
        AssertAvailable(budget, 3 * cost);
    }

    private static void AssertAvailable(GameSendBudget budget, int bytes)
    {
        Assert.True(budget.TryReserve(bytes));
        Assert.False(budget.TryReserve(1));
        budget.Release(bytes);
    }

    private Task Send(uint header, object value) => _gateway.TryExecutePacket(_client, header, HabbiconTestSupport.Incoming(value));

    private void Accept(FrameConnectionTests.Link worker) => _gateway.Deliver(worker.Left, new(Operation.Open, _client.Id));

    private void ExpectPacket(FrameConnectionTests.Link worker, uint header, object value)
    {
        var message = Receive(worker);
        Assert.Equal(Operation.Packet, message.Kind);
        Assert.Equal(_client.Id, message.Client);
        Assert.Equal(header, message.Number);
        Assert.Equal(HabbiconTestSupport.Incoming(value).Buffer.ToArray(), message.Data.ToArray());
    }

    private static GameMessage Receive(FrameConnectionTests.Link worker) =>
        WireCodec.Decode<GameMessage>(worker.RightReceived.Take(TestTimeouts.Token()).Body);
}
