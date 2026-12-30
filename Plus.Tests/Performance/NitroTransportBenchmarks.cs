using System.Buffers.Binary;
using System.Diagnostics;
using System.Net.WebSockets;
using System.Runtime;
using Plus.HabboHotel.GameClients;
using Xunit;

namespace Plus.Tests.Performance;

[CollectionDefinition(nameof(NitroTransportBenchmarks), DisableParallelization = true)]
public sealed class NitroTransportBenchmarkCollection { }

[Collection(nameof(NitroTransportBenchmarks))]
public sealed class NitroTransportBenchmarks
{
    private const int Clients = 32;
    private const int WarmupPairs = 100;
    private const int MeasuredPairs = 200;
    private const int Rounds = 4;

    // Shorter than the login deadline, which would otherwise close the connections first.
    private static readonly TimeSpan ExchangeTimeout = GameClient.LoginDeadline - TimeSpan.FromSeconds(10);

    [Fact]
    public async Task MeasureGamePacketRoundTrips()
    {
        var output = Environment.GetEnvironmentVariable("PLUSEMU_NITRO_BENCHMARK");

        if (string.IsNullOrEmpty(output)) {
            return;
        }

        // The whole exchange must fit in one burst, or the server closes the connection.
        Assert.True(WarmupPairs + MeasuredPairs <= GameClient.PacketBurstLimit);

        await Measure();
        var runs = new List<Run>(Rounds);

        for (var round = 0; round < Rounds; round++) {
            runs.Add(await Measure());
        }

        string[] reports =
        [
            $"Runtime={Environment.Version}; processors={Environment.ProcessorCount}; server_gc={GCSettings.IsServerGC}; warmed; loopback sockets; clients and server share one process",
            $"{Clients} concurrent clients; {WarmupPairs} warmup and {MeasuredPairs} measured pairs per client; {Rounds} rounds; one pair in flight per client",
            Report(runs)
        ];
        await File.WriteAllLinesAsync(output, reports);
    }

    private static async Task<Run> Measure()
    {
        using var provider = NitroTestSupport.Services(new());
        var server = NitroTestSupport.Start(provider);
        var sockets = new List<ClientWebSocket>(Clients);

        try {
            for (var client = 0; client < Clients; client++) {
                sockets.Add(await NitroTestSupport.Connect(server.Port));
            }

            using var timeout = new CancellationTokenSource(ExchangeTimeout);
            await ExchangeAll(sockets, 0, Samples(WarmupPairs), timeout.Token);

            var samples = Samples(MeasuredPairs);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            var bytes = GC.GetTotalAllocatedBytes(true);
            var start = Stopwatch.GetTimestamp();
            await ExchangeAll(sockets, WarmupPairs, samples, timeout.Token);
            var elapsed = Stopwatch.GetElapsedTime(start);
            bytes = GC.GetTotalAllocatedBytes(true) - bytes;

            return new(samples.SelectMany(client => client).ToArray(), elapsed, bytes);
        }
        finally {
            foreach (var socket in sockets) {
                socket.Dispose();
            }

            server.Stop();
        }
    }

    private static double[][] Samples(int pairs) => Enumerable.Range(0, Clients).Select(_ => new double[pairs]).ToArray();

    private static Task ExchangeAll(List<ClientWebSocket> sockets, int first, double[][] samples, CancellationToken token) =>
        Task.WhenAll(sockets.Select((socket, client) => Task.Run(() => Exchange(socket, client, first, samples[client], token), token)));

    private static async Task Exchange(ClientWebSocket socket, int client, int first, double[] samples, CancellationToken token)
    {
        byte[] request = [0, 0, 0, 6, 0, 1, 0, 0, 0, 0];
        var response = new byte[request.Length];

        for (var index = 0; index < samples.Length; index++) {
            // Each value is unique, so a lost, repeated, reordered or misrouted reply cannot match.
            BinaryPrimitives.WriteInt32BigEndian(request.AsSpan(6), (client + 1) << 16 | (first + index));
            var start = Stopwatch.GetTimestamp();
            await socket.SendAsync(request.AsMemory(), WebSocketMessageType.Binary, true, token);
            var count = 0;
            ValueWebSocketReceiveResult received;

            do {
                received = await socket.ReceiveAsync(response.AsMemory(count), token);
                count += received.Count;

                if (received.MessageType != WebSocketMessageType.Binary || count == response.Length && !received.EndOfMessage) {
                    Assert.Fail($"Client {client} got an invalid echo for pair {first + index}.");
                }
            } while (!received.EndOfMessage);

            samples[index] = Stopwatch.GetElapsedTime(start).TotalMicroseconds;

            if (!response.AsSpan(0, count).SequenceEqual(request)) {
                Assert.Fail($"Client {client} got a wrong reply to pair {first + index}: {Convert.ToHexString(response.AsSpan(0, count))}");
            }
        }
    }

    private static string Report(List<Run> runs)
    {
        var samples = runs.SelectMany(run => run.Samples).ToArray();
        Array.Sort(samples);
        var throughput = samples.Length / runs.Sum(run => run.Elapsed.TotalSeconds);
        var rounds = runs.Select(run => run.Samples.Length / run.Elapsed.TotalSeconds).ToArray();
        var bytes = runs.Sum(run => run.Bytes) / samples.Length;

        return $"Kestrel: p50={Percentile(.5):F2}µs p95={Percentile(.95):F2}µs p99={Percentile(.99):F2}µs"
            + $" throughput={throughput:F0} pairs/s (rounds {rounds.Min():F0}-{rounds.Max():F0}) process_allocated={bytes}B/pair n={samples.Length}";

        double Percentile(double fraction) => samples[Math.Clamp((int)Math.Ceiling(samples.Length * fraction) - 1, 0, samples.Length - 1)];
    }

    private sealed record Run(double[] Samples, TimeSpan Elapsed, long Bytes);
}
