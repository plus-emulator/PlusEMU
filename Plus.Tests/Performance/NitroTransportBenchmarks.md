# Nitro transport benchmark

Compares the two game WebSocket transports, `NetCoreServer` and `Kestrel`, over
real loopback sockets.

## Run it

Build in Release first, then run:

```bash
PLUSEMU_NITRO_BENCHMARK=/tmp/nitro-transport.txt \
  dotnet test Plus.Tests/Plus.Tests.csproj -c Release -p:Platform=AnyCPU --no-build \
  --filter FullyQualifiedName~NitroTransportBenchmarks
cat /tmp/nitro-transport.txt
```

| Variable | Meaning |
| --- | --- |
| `PLUSEMU_NITRO_BENCHMARK` | The output file. Without it, the benchmark does nothing. |
| `PLUSEMU_NITRO_TRANSPORT` | Optional. `NetCoreServer` or `Kestrel` runs only that transport. |

## What it does

- Each run starts a new server and connects 32 clients.
- Each client sends one game packet, waits for the reply, then sends the next.
- Each client does 100 warmup pairs, then 200 measured pairs. All clients finish
  the warmup before the measured part starts.
- The 300 pairs fit in the burst of 500 packets that a connection may send. The
  packet limit stays on.
- Each transport does one full run that is not counted, then four measured
  rounds. Every second round runs the transports in reverse order.
- Every packet has a unique value. A lost, repeated, reordered or misrouted reply
  fails the benchmark, and no report is written.

## Read the report

- `p50`, `p95` and `p99` are round trip times, from the start of the send to the
  end of the receive. They cover all measured pairs of all rounds.
- `throughput` is all measured pairs divided by the measured time. `rounds` shows
  the slowest and fastest round. A wide range means the machine was busy.
- `process_allocated` is the managed memory that the whole process allocated per
  pair. It includes the clients, so use it to compare the transports, not as the
  cost of the server alone.

## Limits

- The clients and the server share one process and its processors.
- Each client has one packet in flight, so throughput depends on round trip time.
  It is not the most that a transport can handle.
- Packets are 10 bytes and the handler only echoes them. The benchmark does not
  cover large packets, broadcasts, slow readers, TLS, a proxy or game logic.
- There are no time limits to pass. Compare results only from the same machine
  and the same settings.
