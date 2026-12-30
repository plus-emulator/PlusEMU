# Runtime checks

Use this guide to measure room passes and game sends, and to try the Kestrel
transport safely.

- [Room performance reproduction](README.md) covers room work in memory.
- [Nitro transport benchmark](NitroTransportBenchmarks.md) compares the two
  transports over loopback sockets.
- [Game WebSockets](../../README.md#game-websockets) explains the settings.

## Instruments

The emulator publishes .NET meters but does not export them. Attach a collector
that can read .NET meters. The host and the worker are separate processes, so
collect from both. The worker has `--worker` in its command line and gets a new
process id after each restart.

| Process | Meter | Instrument | Type | Unit |
| --- | --- | --- | --- | --- |
| Worker | `Plus.Rooms` | `room.cycle.duration` | Histogram | `s` |
| Worker | `Plus.Rooms` | `room.cycle.start_delay` | Histogram | `s` |
| Worker | `Plus.Rooms` | `room.cycle.overlaps` | Observable counter | `{attempt}` |
| Host | `Plus.Game.Send` | `game.send.pending` | Up-down counter | `By` |
| Host | `Plus.Game.Send` | `game.send.failures` | Counter | None set, counts closed queues |

### Room passes

- `room.cycle.duration` is the time a pass ran.
- `room.cycle.start_delay` is the wait before a pass ran. It counts from the time
  the pass was queued, or from its planned start if that is later.
- `room.cycle.overlaps` counts attempts to start a pass while another pass held
  the room. One waiting pass can add several attempts, so this is not a count of
  lost passes. It starts again from zero with each worker.
- Full passes are due every 500 ms. Rooms with fast Wired work also run short
  passes between them. Both kinds share the same histograms.
- The instruments have no room label. Many quiet rooms can hide one slow room.

### Kestrel sends

- Only the Kestrel transport publishes `Plus.Game.Send`. No data on
  `NetCoreServer` or the AIR client's TCP listener does not mean that sends are
  healthy.
- `game.send.pending` is the bytes that wait in all Kestrel send queues,
  including the packet being written. It counts changes only while a collector
  listens. Attach before clients connect, or the value can be wrong or negative.
- `game.send.failures` has a `reason` tag.

| Reason | Meaning |
| --- | --- |
| `client_limit` | One client had too many bytes waiting. |
| `packet_limit` | One client had too many packets waiting. |
| `shared_limit` | The queues together reached the shared limit. |
| `timeout` | A write took too long. |
| `write` | The socket write failed. A client that leaves during a write can cause this. |

There is no send time instrument, so you cannot read a p95 or p99 for live
Kestrel sends. Use the transport benchmark for round trip times.

## Transport choice

`NetCoreServer` is the default. Kestrel is opt-in through `Transport` under
`Nitro` in `Config/config.json`. The host reads the setting when it starts. A
worker restart does not apply a change.

One hotel uses one transport for all its web clients. You cannot move only some
players. AIR clients keep their TCP listener with either choice.

## Limits to watch

- A login normally has 30 seconds. A pending ticket gets up to 60 seconds
  from the time the socket opened. Login traffic has a 2 MiB limit per client.
  The gateway can hold up to 64 MiB in total for logins awaiting the worker.
- TCP and Kestrel each have a separate 256 MiB budget for queued payloads.
  Both reserve part of it for clients with small queues. The per-client limit
  is 8 MiB. A slow reader can be disconnected before reaching this limit.
- Each Kestrel session rents an initial 8 KiB receive buffer. Larger receive
  buffers share another 256 MiB per listener. These limits cover specific
  buffers. The process also uses memory for sockets, game state and runtime
  allocations.
- A room cannot be deleted while a placement, item transfer or highscore
  update is in progress. Retry the deletion once the operation has finished.

## Baseline and comparison

1. Use the same machine, build, settings, log level, rooms and player actions for
   each run. Change only the transport.
2. Start on `NetCoreServer` and attach the collector to both processes.
3. Let the hotel warm up. Then record p50, p95, p99 and the number of passes for
   both room histograms. Record the overlap rate, processor use and memory too.
4. Repeat the run several times to see the normal spread.
5. Switch to Kestrel, restart the emulator and repeat the same runs. Record
   pending bytes and failures by reason as well.
6. Run the transport benchmark on the same machine for the round trip comparison.

Read the results with these rules.

- p95 is the time that 95 percent of passes stayed within. p99 shows rarer, slower
  passes and needs more samples to be stable.
- Compare the same percentile over the same length of time. Do not average
  percentiles from different periods or processes.
- Percentiles from histogram buckets are estimates. Keep the same collector and
  buckets for both runs.
- Check the number of passes first. A change in fast Wired work changes the mix,
  and so the percentiles.
- A higher duration points to work inside the pass. A higher start delay with a
  steady duration points to a busy machine or thread pool.
- A pass longer than 0.5 s holds up the next full pass of that room.
- Room passes run in the worker and sockets run in the host. A room change after a
  transport switch can come from load or the machine, so repeat both runs.
- Treat a difference as real only when it is larger than the normal spread.

An older build without these instruments cannot give a room baseline. Use the
in-memory room benchmark to compare builds.

## Staged rollout

Each transport change needs a full emulator restart, which disconnects everyone.
A normal stop clears outstanding login tickets. Issue fresh tickets when players
return. A full restart also clears marketplace statistics in
`catalog_marketplace_data`. Existing offers remain. Back up the database and
`Config/` first. Write down your stop conditions based on your own baseline.

1. Run the smoke checks on a test hotel with `NetCoreServer`.
2. Switch the test hotel to Kestrel and run them again. Use the same proxy and TLS
   setup as the live hotel.
3. Put the new build on the live hotel with `NetCoreServer`. Record a baseline
   through a busy period.
4. Only switch the live hotel if the comparison supports that choice. Schedule
   a maintenance window, set `AllowedOrigins` to your client page origins,
   check login and watch through a busy period.

Stop if logins fail, sessions close without a known cause, pending bytes keep
growing, limit or timeout failures repeat, or p95 or p99 stay above your baseline
spread.

## Rollback

1. Save the logs and metrics.
2. Set `Transport` to `NetCoreServer` and `AllowedOrigins` to `[]`. The emulator
   refuses to start on `NetCoreServer` with an origin list.
3. Restart the whole emulator.
4. Repeat the login, movement and room checks.

Clearing `AllowedOrigins` turns off the server's origin check. If your hotel
requires it, enforce the same list at the reverse proxy before switching.
The server keeps running the new build.

## Multiplayer smoke checks

Run these on a test hotel with each transport. Use four accounts. A and B act,
while C and D watch from separate clients. Include an AIR client if your hotel
supports it.

| Check | Do this | Expect this |
| --- | --- | --- |
| Hand transfer | A takes a drink and gives it to B, at most two tiles away. | A's hand is empty and B holds the drink. A, B, C and D all see the same result. |
| Quick replacement | B takes another hand item right after the transfer. | C and D both end on B's newest item. |
| Changed visit | A gives an item just as B leaves the room. | Nobody sees an item on an avatar that left. B does not carry it into the next room. |
| Movement | A and B walk at the same time, change direction and cross paths. | C and D see the same steps and final tiles, without jumps or stuck avatars. |
| Room transitions | A leaves by the door, uses a teleport and enters again several times. | A appears once in the right room. C and D see each exit and entry once. |
| Worker restart | Force the worker process to end while all four are in a room. | The game sockets stay open. A new worker starts, and logged-in players return to their room. |
| Repeated restart | Force the new worker to end within 10 minutes. | Logged-in players return to the hotel view. |
| Session drain | Have a staff member who outranks B disconnect B while the room is busy. | B gets the packets already waiting if the client keeps up. B then closes and leaves the room once. The others stay connected. |
| Slow drain | Stop B's client from reading, then disconnect B. | The drain ends after at most two seconds. B can log in again. |
| Planned stop | Stop the emulator normally. | Players see the shutdown message, their sessions close and the emulator exits. |

Keep the forced worker checks on a test hotel, because unsaved changes can be
lost. The worker ignores a normal stop signal, so force it to end. Do not end the
host, which holds the sockets. After each restart, attach the collector to the
new worker.

A drain that reaches its limit can add a `write` failure. After all web clients
leave, `game.send.pending` should return to zero if the collector was attached
before they joined.
