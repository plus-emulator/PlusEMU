# Nitro transport benchmark

Measures game packet round trip times over Kestrel WebSockets on loopback.

## Run it

Build in Release first. Set `PLUSEMU_NITRO_BENCHMARK` to the output file.
The benchmark skips the run when the variable is empty or missing.

```bash
PLUSEMU_NITRO_BENCHMARK=/tmp/nitro-transport.txt \
  dotnet test Plus.Tests/Plus.Tests.csproj -c Release -p:Platform=AnyCPU --no-build \
  --filter FullyQualifiedName~NitroTransportBenchmarks
cat /tmp/nitro-transport.txt
```

## What it does

- Each run starts a new server and connects 32 clients.
- Each client sends one game packet, waits for the reply, then sends the next.
- Each client does 100 warmup pairs, then 200 measured pairs. All clients finish
  the warmup before the measured part starts.
- The 300 pairs fit in the burst of 500 packets that a connection may send. The
  packet limit stays on.
- The benchmark discards the first full run, then measures four rounds.
- Every packet has a unique value. A lost, repeated, reordered or misrouted reply
  fails the benchmark, and no report is written.

## Read the report

- `p50`, `p95` and `p99` are round trip times, from the start of the send to the
  end of the receive. They cover all measured pairs of all rounds.
- `throughput` is all measured pairs divided by the measured time. `rounds` shows
  the slowest and fastest round. A wide range means the machine was busy.
- `process_allocated` is the managed memory that the whole process allocated per
  pair. This includes both the clients and the server.

## Limits

- The clients and the server share one process and its processors.
- Each client has one packet in flight, so throughput depends on round trip time.
  The server may handle more packets with several in flight.
- Packets are 10 bytes and the handler only echoes them. The benchmark does not
  cover large packets, broadcasts, slow readers, TLS, a proxy or game logic.
- There are no time limits to pass. Compare results only from the same machine
  and the same settings.

## Broadcasts to a crowd

Use a separate output file for the broadcast benchmark. It runs only when
`PLUSEMU_NITRO_BROADCAST` names a file. The client count defaults to 64 and
accepts values from 1 to 1500.

```bash
PLUSEMU_NITRO_BROADCAST=/tmp/nitro-broadcast.txt \
PLUSEMU_NITRO_BROADCAST_CLIENTS=64 \
  dotnet test Plus.Tests/Plus.Tests.csproj -c Release -p:Platform=AnyCPU --no-build \
  --filter FullyQualifiedName~NitroBroadcastBenchmarks
cat /tmp/nitro-broadcast.txt
```

Each round sends 372 short chat messages and one update for 1500 avatars
through `GameClient.SendBroadcast`. Every socket must receive the complete
binary messages in order. The test compares each message with a separate
single-client encoding and checks the closing handshake for extra messages.
Three warmup rounds precede 30 measured rounds. A round starts only when
every client has finished the previous round.

Timing starts before encoding the first broadcast. `enqueue_ms` ends when
the last broadcast call returns. The client percentiles and `last_ms` end
when each client has verified all messages. The summary uses the last
client in each measured round. `rounds_over_500ms` counts bursts that took
longer to verify than one room cycle. This measures back-to-back bursts
without a fixed send rate.

The clients and Kestrel share one process on loopback. A test handler marks
the sessions as logged in. The shared chat payload uses a fixed receiver
field. The workload excludes room simulation, personalized chat delivery,
worker communication, TLS and database work.

### Broadcast process counters

Run this benchmark alone. Two process samples surround all measured rounds.
They include packet setup, reference encoding, server sends, client checks
and recording each round. Warmup and shutdown are outside this interval.
The server, clients and test runner share the measured memory and CPU.

- `process_elapsed_ms` is wall time. `cpu_ms` sums processor time across
  threads. `mean_cores` divides processor time by wall time.
- `allocated_bytes` counts managed allocations across all threads.
  `allocated_bytes_per_delivery` divides by verified messages across all clients.
- `gen0`, `gen1` and `gen2` count collections for each generation. A higher
  generation collection also counts for younger generations.
- `gc_pause_ms` is total GC pause time. `gc_pause_pct` is its share of wall time.
- `retained_managed_bytes` estimates live managed memory with the sockets
  still connected. The test requests a full collection after the final
  process sample. The estimate includes benchmark buffers and excludes
  native memory. A single sample cannot establish a leak.
