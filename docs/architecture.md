# Server architecture

The host runs Kestrel for game WebSockets and a TCP listener for AIR. A worker runs the hotel. A worker restart can keep a player's socket open. Plugins run in separate processes and exchange messages with the worker.

## Where a change belongs

| Project | Owns | Dependency rule |
| --- | --- | --- |
| `Plus.Domain` | Hotel rules and values, including wallet arithmetic, room geometry, permissions, membership and game simulation | Use the .NET base libraries. Keep SQL, sessions and sockets out. |
| `Plus.Protocol` | Header IDs, revision data, packet readers and writers | Decode and encode data without calling game services. |
| `Plus.Transport` | Admission, byte budgets, rate limits and send queues | Treat packets as bytes. Keep listeners in the host. |
| `Plus.Database` | Connection setup, migration scripts and schema checks | Keep startup and game logic out. |
| `Plus.Game` | Hotel services, live state, stores, outgoing messages and plugin integration | Use the libraries above and plugin contracts. Depend on interfaces for server capabilities. |
| `Plus.Handlers` | Packet dispatch, incoming handlers and the login handshake | Check permission, decode the request and call the game service. Keep SQL and listener implementations out. |
| `Plus Emulator` | Startup, sockets, worker supervision, HTTP and RCON | Compose services, start listeners and select the process role. |
| `Plus.Plugin.Sdk`, `Plus.Plugin.Protocol`, `Plus.PluginHost` | Plugin API, process messages and plugin execution | Keep plugin code independent of game implementation types. |

The assemblies define the dependency boundaries. Some sources stay beside their feature. The project files share source lists so each file compiles once. New code inside `HabboHotel` belongs to `Plus.Game` by default. Put new independent rules in `Plus.Domain`. Place new transport adapters beside the listener in `Communication`.

Inside `Plus.Game`, code that sends packets delegates SQL to stores. Keep independent rules in the domain. The game service coordinates the operation, applies the result to live state and sends updates. Some operations need to hold a lock across several stores. Give each store the caller's connection and transaction, commit once and publish changes in their original order.

For example, `IncomeRewardService` holds the wallet lock and checks balance limits. `IncomeRewardStore` reads and writes the reward rows. The service publishes balances after the commit. The same lock protects both the decision and the update to the live wallet.

## Following a player action

1. The host checks admission and frames the request. The gateway handles the handshake and forwards traffic to the current worker. Only that worker may acknowledge a login or update resume state.
2. The packet manager checks the header, authentication and required permissions. The handler reads the request and calls a game service. Check current ownership, room membership and permissions again at the point of mutation.
3. The service applies domain rules under the relevant state owner's synchronization. For a wallet purchase, compute valid balances, commit the purchase and balances together, then publish the new balances.
4. Compose the resulting messages and send them in order. A room entry snapshot describes current state. A live broadcast reports a change. A callback can move a player or replace an item before the next send, so recheck the visit and item revision.
5. The host queues encoded bytes per session. A slow connection can reach a queue limit and close. A partial write leaves the remaining bytes at the front of the queue.

## Broadcast delivery

A broadcast owns the encoded bytes for each client revision, packet factory,
client type and outgoing header. It checks each visit before delivery. A client
with outgoing encryption receives its own transformed copy.

For an unencrypted broadcast between 1 KiB and 256 KiB, the worker can send
the payload once and send its sequence number with each subsequent client ID.
The writer tracks one immutable slice. Switching slices starts a new sequence.
The host expands each reference before looking up the client. A stale first
recipient cannot prevent delivery to the others. References expire with the
worker connection. Deploy matching worker and host binaries.

The worker queue counts the full payload for each delivery. Its writer can
combine frames that are already queued into one pipe write. The host still
checks the worker and socket budget for each client. Large WebSocket messages
use binary fragments with one final fragment. The queue retains the full
message until that last write completes.

## Room scheduling and movement

The game loop requests a full update every 500 ms on a monotonic clock.
A busy room keeps one pending update. New requests merge into it until the
room can run. Fast Wired passes and direct wakes use the same slot and yield
to the pending update. A slow room can wait while other rooms run.

Use `RoomOwnerScope` to hold the navigation lock for synchronous room work.
Release it on the acquiring thread before awaiting a task. Actions posted from
another thread go through the room command queue. Check the actor's current
visit and rights after waiting for ownership. Keep external calls outside the
scope when the operation allows it.

Movement takes one snapshot in virtual ID order. A slot in that snapshot
records whether the actor landed a step. Recheck eligibility before announcing
the next step. Send the movement update before the Wired effects of that step.

## Startup and changes

`Core/Composition` separates shared, host, worker and game registrations. The host registers only the handshake handlers. The worker discovers game packet handlers in `Plus.Handlers`. Startup checks the schema before game services load. Startup services in the same phase can run concurrently. Give a dependent service a later start order.

Build the solution with the `Any CPU` platform. Run `ServerArchitectureTests` for assembly dependencies and handler boundaries. `GameServiceRegistrationTests` matches headers to handlers. `GameServiceBoundaryTests` checks the game source for types that call both Dapper and packet delivery methods. It groups partial declarations together. This check uses method names. Test the actual transaction and packet order separately. Add tests for the rule, the transaction or service, and the packets seen by the affected players. For timing changes, cover disconnects, re-entry and overlapping actions. See [runtime checks](../Plus.Tests/Performance/RuntimeChecks.md) for profiling and multiplayer checks.

Deploy all binaries and `snowstorm/` from the same release. Preserve the hotel's existing `Config/` values and merge new settings. Start the server from the deployment directory. It reads `Config/` there and writes `revisions/example.json` on startup. Move other revision JSON files aside to avoid stale or duplicate packet mappings.

Code compiled directly against types moved out of `Plus Emulator.dll` needs a rebuild. The supported plugin entry point remains the plugin SDK.
