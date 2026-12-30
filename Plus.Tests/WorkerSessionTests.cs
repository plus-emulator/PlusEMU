using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Plus.Communication.Flash;
using Plus.Communication.Packets;
using Plus.Communication.Packets.Incoming;
using Plus.Communication.Packets.Incoming.Handshake;
using Plus.Communication.Packets.Outgoing.Rooms.Chat;
using Plus.Communication.Revisions;
using Plus.Communication.Worker;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Users.Authentication;
using Plus.Plugin.Protocol;
using Plus.Tests.Plugins;
using Xunit;

namespace Plus.Tests;

public sealed class WorkerSessionTests
{
    [Fact]
    public async Task ClosingAWaitingSessionCancelsItsResumeWithoutReleasingAnotherSlot()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = 0;
        var login = CatalogSnapshotTestSupport.Proxy<ISsoLoginService>((_, _) =>
        {
            Interlocked.Increment(ref started);

            return release.Task;
        });
        using var link = new FrameConnectionTests.Link(4096);
        var server = new WorkerServer(link.Left, null!, null!, null!, TestLogging.GameClient, login, null!, new(true, []), null!);
        var active = Enumerable.Range(1, 4).Select(id => server.Resume(Client(), id, 0)).ToList();

        try {
            var client = Client();
            var waiting = server.Resume(client, 5, 0);
            Assert.False(waiting.IsCompleted);
            client.Disconnect();
            await waiting.WaitAsync(TimeSpan.FromSeconds(5));
            active.Add(server.Resume(Client(), 6, 0));

            Assert.Equal(4, Volatile.Read(ref started));
        }
        finally {
            release.TrySetResult();
        }

        await Task.WhenAll(active).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(5, Volatile.Read(ref started));

        static FlashGameClient Client() => new(TestGameServer.Instance, new FlashPacketFactory(), TestLogging.GameClient);
    }

    [Fact]
    public async Task ClosingAnActiveResumeReturnsItsSlotWithoutLoggingOrDisconnectingAgain()
    {
        var log = new MalformedPacketTests.RecordingLogger<GameClient>(LogLevel.Trace);
        var disconnects = 0;
        var client = new FlashGameClient(TestGameServer.Instance, new FlashPacketFactory(), log)
        {
            DisconnectRequested = () => Interlocked.Increment(ref disconnects)
        };
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = 0;
        var login = CatalogSnapshotTestSupport.Proxy<ISsoLoginService>((_, args) =>
        {
            if (ReferenceEquals(args[0], client)) {
                return Task.Delay(Timeout.InfiniteTimeSpan, client.Closed);
            }

            Interlocked.Increment(ref started);

            return release.Task;
        });
        using var link = new FrameConnectionTests.Link(4096);
        var server = new WorkerServer(link.Left, null!, null!, null!, log, login, null!, new(true, []), null!);
        var active = server.Resume(client, 1, 0);
        Assert.False(active.IsCompleted);
        client.Disconnect();
        await active.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, Volatile.Read(ref disconnects));
        Assert.Empty(log.Entries);

        var next = Enumerable.Range(2, 5).Select(id => server.Resume(
            new FlashGameClient(TestGameServer.Instance, new FlashPacketFactory(), log), id, 0)).ToArray();

        try {
            Assert.Equal(4, Volatile.Read(ref started));
        }
        finally {
            release.TrySetResult();
        }

        await Task.WhenAll(next).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(5, Volatile.Read(ref started));
    }

    [Fact]
    public async Task AnUnrelatedResumeCancellationStillReachesThePacketHandler()
    {
        var login = CatalogSnapshotTestSupport.Proxy<ISsoLoginService>((_, _) => Task.FromCanceled(new CancellationToken(true)));
        using var link = new FrameConnectionTests.Link(4096);
        var server = new WorkerServer(link.Left, null!, null!, null!, TestLogging.GameClient, login, null!, new(true, []), null!);
        var client = new FlashGameClient(TestGameServer.Instance, new FlashPacketFactory(), TestLogging.GameClient);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => server.Resume(client, 1, 0));
    }

    [Fact]
    public void SharedRoomFramesStillCheckEachVisitAndKeepEncryptedSendsPrivate()
    {
        using var opened = new System.Collections.Concurrent.BlockingCollection<GameClient>();
        var login = CatalogSnapshotTestSupport.Proxy<ISsoLoginService>((_, args) =>
        {
            opened.Add((GameClient)args[0]!);

            return Task.CompletedTask;
        });
        using var link = new FrameConnectionTests.Link(4096);
        using var packets = new PacketManager([new SSOTicketEvent(login)], NullLogger<PacketManager>.Instance);
        var server = new WorkerServer(link.Left, packets, new RevisionsCache(), new FlashPacketFactory(), TestLogging.GameClient,
            login, null!, new(false, []), null!);
        var composer = new ChatComposer(7, new string('x', 1600), 0, 0, 0);
        var revision = new Revision { InternalIdToOutgoingIdMapping = new Dictionary<uint, uint> { [composer.MessageId] = 123 } };

        GameClient Open()
        {
            var id = Guid.NewGuid();
            var open = new OpenClient("127.0.0.1", true, false, false, null);
            Send(new(Operation.Open, id, Data: JsonSerializer.SerializeToUtf8Bytes(open)));
            Assert.Equal(Operation.Open, Receive().Kind);
            Send(new(Operation.Packet, id, ClientPacketHeader.SSOTicketEvent, HabbiconTestSupport.Incoming("login").Buffer));
            var client = opened.Take(TestTimeouts.Token());
            client.Revision = revision;

            return client;
        }

        var first = Open();
        var departed = Open();
        var encrypted = Open();
        var last = Open();
        encrypted.ActivateLegacyCrypto([1, 2, 3, 4, 5]);
        GameClient.SendBroadcast(composer, [first, departed, encrypted, last], client => client != departed);
        var shared = Receive();
        var personal = Receive();
        var repeat = Receive();
        Assert.Equal((first.Id, Operation.SharedPacket), (shared.Client, shared.Kind));
        Assert.Equal((encrypted.Id, Operation.Packet), (personal.Client, personal.Kind));
        Assert.False(shared.Data.Span.SequenceEqual(personal.Data.Span));
        Assert.Equal((last.Id, Operation.RepeatPacket, shared.Number), (repeat.Client, repeat.Kind, repeat.Number));
        Assert.True(repeat.Data.IsEmpty);
        Assert.Empty(link.RightReceived);

        void Send(GameMessage message) => server.OnFrame(MessageKind.Game, WireCodec.Encode(message));
        GameMessage Receive() => WireCodec.Decode<GameMessage>(link.RightReceived.Take(TestTimeouts.Token()).Body);
    }

    [Fact]
    public async Task TheWorkerSendsOnlyTheEncodedSliceAndClosesOnAnOversizedPacket()
    {
        var connected = new TaskCompletionSource<GameClient>(TaskCreationOptions.RunContinuationsAsynchronously);
        var login = CatalogSnapshotTestSupport.Proxy<ISsoLoginService>((_, args) =>
        {
            connected.TrySetResult((GameClient)args[0]!);

            return Task.CompletedTask;
        });
        using var link = new FrameConnectionTests.Link(4096);
        using var packets = new PacketManager([new SSOTicketEvent(login)], NullLogger<PacketManager>.Instance);
        var server = new WorkerServer(link.Left, packets, new RevisionsCache(), new FlashPacketFactory(), TestLogging.GameClient,
            login, null!, new(false, []), null!);
        var id = Guid.NewGuid();
        var open = new OpenClient("127.0.0.1", true, true, false, null);
        Send(new(Operation.Open, id, Data: JsonSerializer.SerializeToUtf8Bytes(open)));
        Assert.Equal(Operation.Open, Receive().Kind);
        Send(new(Operation.Packet, id, ClientPacketHeader.SSOTicketEvent, HabbiconTestSupport.Incoming("login").Buffer));
        var client = await connected.Task.WaitAsync(TimeSpan.FromSeconds(5));
        byte[] source = [0, 1, 2, 3];
        client.SendEncoded(source.AsMemory(1, 2));
        var message = Receive();

        Assert.Equal(Operation.Packet, message.Kind);
        Assert.Equal(id, message.Client);
        Assert.Equal(new byte[] { 1, 2 }, message.Data.ToArray());

        client.SendEncoded(new byte[GameClient.SendBufferLimit + 1]);
        Assert.Equal(Operation.Close, Receive().Kind);
        Assert.True(client.Closed.IsCancellationRequested);

        void Send(GameMessage message) => server.OnFrame(MessageKind.Game, WireCodec.Encode(message));
        GameMessage Receive() => WireCodec.Decode<GameMessage>(link.RightReceived.Take(TestTimeouts.Token()).Body);
    }
}
