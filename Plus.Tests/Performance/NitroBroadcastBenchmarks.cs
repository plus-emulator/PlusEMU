using System.Diagnostics;
using System.Net.WebSockets;
using System.Runtime;
using Plus.Communication.Flash;
using Plus.Communication.Packets;
using Plus.Communication.Packets.Outgoing;
using Plus.Communication.Packets.Outgoing.Rooms.Chat;
using Plus.Communication.Packets.Outgoing.Rooms.Engine;
using Plus.Communication.Revisions;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Rooms;
using Xunit;

namespace Plus.Tests.Performance;

[Collection(nameof(NitroTransportBenchmarks))]
public sealed class NitroBroadcastBenchmarks
{
    private const int Avatars = 1500;
    private const int Chats = 372;
    private const int Warmups = 3;
    private const int Rounds = 30;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    [Fact]
    public async Task MeasureRoomBroadcasts()
    {
        var output = Environment.GetEnvironmentVariable("PLUSEMU_NITRO_BROADCAST");

        if (string.IsNullOrEmpty(output)) {
            return;
        }

        var count = int.Parse(Environment.GetEnvironmentVariable("PLUSEMU_NITRO_BROADCAST_CLIENTS") ?? "64");
        Assert.InRange(count, 1, Avatars);
        var audience = new Audience(count);
        using var provider = NitroTestSupport.Services(new() { TrustedProxies = [], MaxConnectionsPerIp = count }, packets: audience);
        var server = NitroTestSupport.Start(provider);
        var sockets = new List<ClientWebSocket>(count);

        try {
            using var setup = new CancellationTokenSource(Timeout);

            for (var index = 0; index < count; index++) {
                var socket = await NitroTestSupport.Connect(server.Port);
                sockets.Add(socket);
                await socket.SendAsync(NitroTestSupport.Frame(index).AsMemory(), WebSocketMessageType.Binary, true, setup.Token);
            }

            var sessions = await Task.WhenAll(audience.Joined.Select(slot => slot.Task)).WaitAsync(setup.Token);
            var results = await Measure(sockets, sessions);

            using var closing = new CancellationTokenSource(Timeout);
            await Task.WhenAll(sockets.Select((socket, index) => ExpectEnd(socket, sessions[index], closing.Token)));
            await File.WriteAllLinesAsync(output, results);
        }
        finally {
            foreach (var socket in sockets) {
                socket.Dispose();
            }

            server.Stop();
        }
    }

    private static async Task<List<string>> Measure(List<ClientWebSocket> sockets, GameClient[] sessions)
    {
        var expected = new List<ReadOnlyMemory<byte>>(Chats + 1);
        var reference = new FlashGameClient(TestGameServer.Instance, new FlashPacketFactory(), TestLogging.GameClient)
        {
            Revision = sessions[0].Revision,
            SendOwned = expected.Add
        };
        var buffers = sockets.Select(_ => new byte[8192]).ToArray();
        var results = new List<string>
        {
            $"Runtime={Environment.Version} processors={Environment.ProcessorCount} server_gc={GCSettings.IsServerGC} loopback shared_process=true",
            $"clients={sockets.Count} avatars={Avatars} chats={Chats} warmup={Warmups} measured={Rounds}"
        };
        var slowest = new double[Rounds];
        using var process = Process.GetCurrentProcess();
        var before = default(ProcessSample);

        for (var round = 0; round < Warmups + Rounds; round++) {
            if (round == Warmups) {
                before = ProcessSample.Read(process);
            }

            var packets = Burst(round);
            expected.Clear();

            foreach (var packet in packets) {
                reference.Send(packet);
            }

            Assert.Equal(packets.Length, expected.Count);
            using var timeout = new CancellationTokenSource(Timeout);
            var reads = sockets.Select((socket, index) => Verify(socket, index, round, buffers[index], expected, timeout.Token)).ToArray();
            var start = Stopwatch.GetTimestamp();

            foreach (var packet in packets) {
                GameClient.SendBroadcast(packet, sessions);
            }

            var queued = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            var finishes = await Task.WhenAll(reads);

            if (round < Warmups) {
                continue;
            }

            var times = finishes.Select(end => Stopwatch.GetElapsedTime(start, end).TotalMilliseconds).ToArray();
            Array.Sort(times);
            var measured = round - Warmups;
            slowest[measured] = times[^1];
            results.Add($"round={measured + 1} bytes_per_client={expected.Sum(message => message.Length)} enqueue_ms={queued:F3}"
                + $" p50_ms={Percentile(times, .5):F3} p95_ms={Percentile(times, .95):F3} p99_ms={Percentile(times, .99):F3} last_ms={times[^1]:F3}");
        }

        var after = ProcessSample.Read(process);
        var deliveries = sockets.Count * (Chats + 1) * Rounds;
        var allocated = after.Allocated - before.Allocated;
        var elapsed = Stopwatch.GetElapsedTime(before.Timestamp, after.Timestamp);
        var cpu = after.Cpu - before.Cpu;
        var pauses = after.Pauses - before.Pauses;
        var retained = GC.GetTotalMemory(forceFullCollection: true);
        results.Add($"process_elapsed_ms={elapsed.TotalMilliseconds:F3} cpu_ms={cpu.TotalMilliseconds:F3} mean_cores={cpu / elapsed:F3}"
            + $" allocated_bytes={allocated} allocated_bytes_per_delivery={(double)allocated / deliveries:F2}");
        results.Add($"gen0={after.Gen0 - before.Gen0} gen1={after.Gen1 - before.Gen1} gen2={after.Gen2 - before.Gen2}"
            + $" gc_pause_ms={pauses.TotalMilliseconds:F3} gc_pause_pct={100 * (pauses / elapsed):F3} retained_managed_bytes={retained}");
        Array.Sort(slowest);
        results.Add($"verified_messages={deliveries} last_client_p50_ms={Percentile(slowest, .5):F3}"
            + $" last_client_p95_ms={Percentile(slowest, .95):F3} worst_ms={slowest[^1]:F3} rounds_over_500ms={slowest.Count(ms => ms > 500)}");

        return results;
    }

    private readonly record struct ProcessSample(long Timestamp, TimeSpan Cpu, long Allocated, TimeSpan Pauses, int Gen0, int Gen1, int Gen2)
    {
        public static ProcessSample Read(Process process)
        {
            process.Refresh();

            return new(Stopwatch.GetTimestamp(), process.TotalProcessorTime, GC.GetTotalAllocatedBytes(precise: true),
                GC.GetTotalPauseDuration(), GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2));
        }
    }

    private static double Percentile(double[] sorted, double fraction) => sorted[(int)Math.Ceiling(sorted.Length * fraction) - 1];

    private static IServerPacket[] Burst(int round)
    {
        var packets = new IServerPacket[Chats + 1];

        for (var speaker = 0; speaker < Chats; speaker++) {
            packets[speaker] = new ChatComposer(speaker, $"Move {round:D2} {speaker:D3}", 0, 2, 0);
        }

        packets[^1] = new UserUpdateComposer([.. Enumerable.Range(0, Avatars).Select(id =>
            new RoomUserStatusSnapshot(id, round, id % 64, "0.0", 2, 2, $"/mv {round + 1},{id % 64},0.0//"))]);

        return packets;
    }

    private static async Task<long> Verify(ClientWebSocket socket, int client, int round, byte[] buffer,
        List<ReadOnlyMemory<byte>> expected, CancellationToken token)
    {
        for (var index = 0; index < expected.Count; index++) {
            var remaining = expected[index];
            ValueWebSocketReceiveResult result;

            do {
                result = await socket.ReceiveAsync(buffer.AsMemory(), token);

                if (result.MessageType != WebSocketMessageType.Binary || result.Count > remaining.Length
                    || !buffer.AsSpan(0, result.Count).SequenceEqual(remaining.Span[..result.Count])) {
                    Assert.Fail($"Unexpected broadcast for client {client}, round {round}, packet {index}.");
                }

                remaining = remaining[result.Count..];
            } while (!result.EndOfMessage);

            if (!remaining.IsEmpty) {
                Assert.Fail($"Truncated broadcast for client {client}, round {round}, packet {index}.");
            }
        }

        return Stopwatch.GetTimestamp();
    }

    private static async Task ExpectEnd(ClientWebSocket socket, GameClient session, CancellationToken token)
    {
        session.DisconnectAfterSends();
        var end = await socket.ReceiveAsync(new byte[1].AsMemory(), token);
        Assert.Equal(WebSocketMessageType.Close, end.MessageType);
        Assert.Equal(WebSocketCloseStatus.NormalClosure, socket.CloseStatus);
        await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, token);
    }

    private sealed class Audience(int count) : IPacketManager
    {
        public TaskCompletionSource<GameClient>[] Joined { get; } = Enumerable.Range(0, count)
            .Select(_ => new TaskCompletionSource<GameClient>(TaskCreationOptions.RunContinuationsAsynchronously)).ToArray();

        private readonly Revision _revision = new()
        {
            InternalIdToOutgoingIdMapping = new Dictionary<uint, uint>
            {
                [ServerPacketHeader.ChatComposer] = 222,
                [ServerPacketHeader.UserUpdateComposer] = 111
            }
        };

        public Task TryExecutePacket(GameClient session, uint messageId, IIncomingPacket packet)
        {
            session.Revision = _revision;
            session.IsAuthenticated = true;
            Joined[packet.ReadInt()].SetResult(session);

            return Task.CompletedTask;
        }
    }
}
