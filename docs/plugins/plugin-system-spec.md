# Plus plugin system - specification (draft 15)

Status: ready to start phase 0. Phase 0 settles the open points in section 16.1 before any runtime code is written. Nothing in this document is built yet.

## 1. Summary

A Plus plugin is a normal .NET DLL. The hotel owner puts it in the `plugins` folder and the server loads it. There is no approval step.

Plugins do not run inside the emulator. They run in a separate **plugin process** that Plus starts and watches. The emulator and the plugin process talk over a local channel. A plugin uses one stable SDK (`Plus.Plugin.Sdk`) and never references the emulator project.

The main decisions:

| Topic | Decision |
|---|---|
| Plugin format | A prebuilt DLL, alone or in a folder with its dependencies. Any .NET code and any NuGet package is allowed inside it |
| Install | Copy the file into the `plugins` folder. It loads at the next start or with `plugins reload` |
| Isolation | Plugin code never runs in the emulator process |
| API | A separate contract assembly, `Plus.Plugin.Sdk`. Plugins see SDK types, never `Room`, `Habbo` or `GameClient` |
| Stability | A plugin that crashes, hangs or runs out of memory takes down only the plugin process. Plus restarts it. The emulator keeps running |
| Memory | The plugin process has a memory limit. A restart frees everything. The emulator holds no plugin code |
| Trust | A plugin is trusted code, like any program the owner installs on the server. The owner chooses which plugins to run |
| Client | A plugin can have a client part for Volt. The client part is a folder in the Volt folder, not in the emulator. The [Volt plan](volt-plugins-and-themes-plan.md) describes Volt plugins and themes |
| Release | One release with everything in this document |

What the design protects against:

| Problem | Result |
|---|---|
| A plugin crashes: unhandled error, stack overflow, `Environment.FailFast` | Only the plugin process ends. Plus restarts it |
| A plugin hangs or loops forever | The emulator stops waiting after a short time limit and carries on. Plus restarts the plugin process |
| A plugin uses too much memory, or leaks | The plugin process reaches its limit and is restarted |
| A plugin is slow | Every wait on a plugin has a time limit and a budget. The game keeps its speed |
| A plugin pays a reward twice or loses player data after a crash | Rewards carry a "once only" key, and plugin data is saved together with the event position |
| A plugin sends broken or too many messages to the emulator | Every message is checked and limited. The process is restarted |
| A player sends bad data to a plugin through the client | Client messages for plugins are checked for size and rate before they reach the plugin |

What it does not protect against: a plugin that is written to do harm. A plugin runs as the same operating system user as the emulator. Section 15 says what that means.

## 2. Goals

1. **Extensible.** A plugin can add commands, react to and change game events, add Wired boxes and furniture behaviour, keep its own data, and talk to the client. Level systems and battle passes must be possible.
2. **Easy.** A plugin is one small project. The owner installs it by copying one file or folder. Handlers are found by type; the author registers nothing by hand.
3. **Stable.** A failing plugin does not stop the server or the boot.
4. **Memory safe.** A plugin cannot grow the emulator's memory. Its own memory has a limit.
5. **No new doors.** The plugin system gives players and outsiders no new way to attack the hotel.
6. **Fast enough on small servers.** One CPU core and little memory must be enough for a normal set of plugins.
7. **Stable API.** Plugins keep working when the emulator's internal code changes.

Not in this release (section 16 lists them as "later"): lock-down of the plugin process by the operating system, a permission list that the owner approves, plugin-to-plugin messages, package signatures and remote install, a marketplace, Wired selectors, addons and variables from plugins.

## 3. Facts this design rests on

**From Microsoft.** The .NET tutorial on plugins says: "Untrusted code cannot be safely loaded into a trusted .NET process." Unloading a plugin from a running .NET process is "cooperative": one forgotten reference keeps it in memory. .NET cannot stop a running thread, cannot catch a stack overflow, and cannot limit the memory of one plugin inside a process.

What this means for Plus: only a process boundary gives hard answers to "a plugin must not crash the server" and "a plugin must not leak the server's memory". So plugin code runs in its own process.

**Cost of the process boundary.** A call from the emulator into the plugin process and back costs a few microseconds on a fast core, and a few tens of microseconds on a slow one. A one-way event costs far less, because events are sent in batches. A plugin process needs about 60 to 100 MB of memory. These costs are small when the SDK avoids chatty calls, so the SDK is designed for few round trips (section 8.4). Phase 0 measures the channel on a one-core server before anything else is built.

**From Plus today.**

- `Program.cs` loads plugin DLLs into the emulator before the container is built and adds their types to the host container. A plugin can replace any host service, can crash the server, and can never be unloaded.
- A plugin references the emulator project, so every internal class is its API.
- `WiredBoxRegistry` is a fixed table, and the Wired engine names boxes in many places. The engine has six kinds of box. A stack whose condition fails runs its "else" actions. `ItemInteractorFactory` switches on an enum.
- Plus has very few events. Most actions (login, chat, walk, place furni) have no hook.
- Packets run on network threads. A room tick holds the room lock for the whole pass, and the Wired pass runs every 50 ms. Chat does not take the room lock.
- A packet id that is not in the revision map is dropped before `PacketManager` sees it.
- Plus is released for Linux and Windows, as one self-contained file.

## 4. Overview

```
  plugins/                      Emulator process                      Plugin process
  +---------------+     +-----------------------------+      +---------------------------+
  | levels.dll    |     | Reads the manifest only.    |      | Plus.PluginHost           |
  | wardrobe/     | --> | Never loads plugin code.    |      |  - loads the plugin DLLs  |
  |   wardrobe.dll|     |                             |      |  - SDK runtime            |
  |   Some.Lib.dll|     | Plugin manager              |      |  - plugin code            |
  +---------------+     |  - starts and watches the   |      +---------------------------+
                        |    plugin process           |                  ^
                        |  - limits                   |                  |
                        |  - ledger of registrations  |                  |
                        |          ^                  |                  |
                        |          |   local channel (events, hooks, calls)
                        |          +---------------------------------------+
                        |  SDK endpoints: check every message             |
                        |          ^                  |
                        |  Game code: rooms, players, wired, ...          |
                        +-----------------------------+
```

New projects in the solution:

- `Plus.Plugin.Sdk` - the contract that authors reference, and the small runtime that runs next to their code in the plugin process.
- `Plus.Plugin.Protocol` - the messages of the channel, with generated code to write and read them.
- `Plus.PluginHost` - the program that runs as the plugin process. It ships with the emulator, so the two always speak the same protocol version.
- The plugin manager and the SDK endpoints live in the emulator, in `Plugins/`.

## 5. Why a separate process

| | In the emulator process | In a plugin process (this design) |
|---|---|---|
| Plugin crash, stack overflow | Kills the server | Kills the plugin process only |
| Endless loop | Cannot be stopped | The emulator stops waiting; the process is restarted |
| Memory limit, leaks | Not possible per plugin | Limit on the process; restart frees all |
| What a plugin may use | Everything, also emulator internals that change with each version | Any .NET code and any NuGet package, and a stable SDK for the game |
| Speed of a call | Nanoseconds | Microseconds |
| Memory | No extra | 60 to 100 MB per plugin process |
| API style | Direct objects | Messages: events carry data, calls are `async` |

The price is the last three rows. Sections 8 and 9 keep it small.

## 6. A plugin on disk

The owner copies one of these into the `plugins` folder:

- `levels.dll` - a plugin in one file.
- `wardrobe/` - a folder with `wardrobe.dll` and the DLLs it depends on.

The client part of a plugin and the themes of Volt are not here. They sit in the Volt folder, and Volt loads them itself. The emulator does not read, store or serve client files. The [Volt plan](volt-plugins-and-themes-plan.md) describes them.

**Manifest.** The author writes a `plugin.json` in the project. The SDK embeds it in the DLL when the project is built.

```json
{
  "id": "levels",
  "name": "Level System",
  "version": "1.2.0",
  "authors": ["Example Author"],
  "sdk": "1.0"
}
```

Rules:

- `id` has 3 to 24 lower-case letters and digits and starts with a letter. It has no separator, so `plg_<id>_<table>` always names one plugin. Names such as `plus`, `admin`, `core`, `volt` and `system` are reserved. The id is the prefix for the plugin's tables, settings, texts, permission keys, Wired boxes, interactions and messages. Two plugins cannot share an id.
- `version` follows Semantic Versioning. `sdk` is the SDK version the plugin was built for. The host refuses a plugin that needs a newer SDK and tells the owner. The plugin host always supplies its own copy of the SDK runtime, so an older plugin runs against the current one.
- `messages` is an optional whole number. Without it the number is 0. A plugin with a client part sets it, and raises it when it changes its messages in a way that an older client part cannot read. The client part states the same number. Volt starts the client part only when the two numbers are equal.
- `photo` is optional. It names a request of the plugin. The camera asks it for each photo, and the client part draws the answer in the photo.
- **The emulator never loads a plugin DLL.** It reads the manifest with a metadata reader, as data, with a size limit.
- **Staging.** Before a plugin starts, the emulator copies its files to a staging folder, and the plugin process loads the copy. So the owner can replace the file in `plugins` while the plugin runs, also on Windows, and then run `plugins reload`.
- **Marketplace plugins.** A plugin is a marketplace plugin when the start list names its id or when its folder has a `.managed` marker. The start list is `marketplace/managed.json` next to the plugins folder. The option `Plugins:StartList` changes the path, which is relative to the plugins folder. The emulator only reads the file, and reads it again before each start. A marketplace plugin starts only when the list says `on`, the marker has the same id and installation number, and the staged copy has the hash of the list. In every other case it does not start, also when the list is missing or broken. The ids of the last good list then still belong to the marketplace. A folder with a link, a special file or a name that is not valid text is refused. A second folder or a loose DLL with the id of a marketplace plugin is refused. The rules are in section 9.1 of the [marketplace specification](marketplace-spec.md).
- Each plugin gets a private data folder for its own files.

## 7. The plugin process

### 7.1 Start, groups and limits

Plus starts its own executable a second time, with the switch `--plugin-host`. So a release is still one file, and the plugin process always matches the emulator. The channel is a pair of pipes that only the child inherits; there is no file and nothing listens on the network. The plugin host loads each plugin into its own load context, so two plugins can use different versions of the same library.

**Process groups.** The owner picks a mode:

| Mode | Processes | Trade-off |
|---|---|---|
| `single` (default) | One process for all plugins | Least memory. When one plugin crashes, the others restart with it |
| `perPlugin` | One process per plugin | A crash touches only that plugin. Each process costs memory |

The owner can also mark a single plugin to run alone. That is useful for a plugin that crashes often. A marketplace plugin always runs alone.

**Limits per process** (the owner can change them): a memory limit, a limit on messages per second, a limit on calls in flight, and a largest message size. The plugin process gets a .NET heap limit below the memory limit. The emulator also reads the memory of the process every few seconds and restarts it when it stays above the limit. On Windows a job object holds the memory limit and ends the plugin process when the emulator ends.

### 7.2 When a plugin process fails

- **Crash or kill.** The emulator sees the channel close. Every waiting hook is skipped at once. Plus restarts the process with a growing delay.
- **Who did it.** The plugin host tells the emulator which plugin's code it is about to run, as part of the normal messages. A plugin that causes the end of its process twice in 10 minutes is switched off, and the owner is told. Work that went well in between does not reset this count, so a player cannot keep a broken command alive.
- **A process that keeps ending.** When a plugin process ends 5 times in a row and no single plugin can be named, all its plugins are switched off.
- **A stuck handler.** A handler on the plugin's queue that runs longer than 30 seconds is reported by the plugin host. The emulator restarts the process and counts it against that plugin. Work that a handler started and did not wait for is timed in the same way.
- **A start that never ends.** A plugin that does not start in time is marked as failed. The emulator then replaces the process, so the other plugins run in a clean process without it. A failed plugin stays failed until the owner starts it again.
- **A process that is gone.** The emulator watches the end of the process itself, not only the end of the channel. A process that the plugin started can keep the channel open.
- **Console output.** A line that a plugin process writes to its console is cut at 4096 characters, and at most 300 lines per minute reach the log.
- **Hang.** A hook that does not answer in time is skipped (section 9). After three timeouts in a row the emulator stops waiting on that process at all: every hook for it is skipped at once until the process answers a ping. If it stays silent, it is restarted.
- **Bad messages.** A message that is malformed or breaks a limit ends the process. It is treated like a crash.
- **Boot.** Plugin processes start after the core services. The network listeners wait for the plugins up to a limit, then open anyway. `--no-plugins` starts the server without plugins.

What the game does while a plugin is not running (starting, restarting, disabled):

| Extension | Behaviour |
|---|---|
| Hooks that can cancel or change | Treated as absent. This is also true for hooks marked "cancel on error": a hotel where nobody can chat or walk is worse than a missing check. Staff see a notice that the plugin is down |
| Wired boxes | Do nothing. A condition is "skipped": the stack does not run at all, neither its actions nor its "else" actions |
| Furniture interactions | The furni is a plain furni: a use switches its state as the hotel does for a furni without an interaction. A plugin that runs but answers too late changes nothing |
| Balls | Keep working with the numbers of their last registration. A ball needs no plugin process |
| Commands | Answer "this plugin is not available" |
| Reliable events | Kept in a buffer and sent after the restart (section 8.3) |

After a restart the emulator sends the plugin a snapshot of the players who are online: their public data, the room each one is in, and which client parts are ready. So its local data is correct again.

## 8. The channel

### 8.1 Transport and limits

- Binary messages with generated code to write and read them. No reflection and no general-purpose serializer on the emulator side.
- A handshake at the start exchanges the protocol version. The plugin host ships with the emulator, so the two match; the handshake refuses anything else.
- The emulator checks every message from a plugin process: sizes, value ranges, ids and ownership. A bug in a plugin must not be able to corrupt the emulator.
- The emulator spends a bounded amount of memory and database work on one plugin process: a largest message size, a cap on calls in flight, a rate limit, a bounded event buffer, and a small separate database pool with a statement time limit for plugin storage.
- **Large messages.** The emulator ends a plugin process that sends a message above the largest size (256 KB by default). So the plugin process refuses a call that is larger, with the error "invalid", before it sends it. Rows of players go in several messages in both directions when they are many or large.

### 8.2 Kinds of message

| Kind | Direction | Answer | Used for |
|---|---|---|---|
| Event | Emulator to plugin | None | "This happened": login, chat, step, purchase |
| Hook | Emulator to plugin | Yes, within a time limit | "May this happen, and with which values?": chat filter, walk filter, Wired box |
| Call | Plugin to emulator | Yes | SDK calls: give currency, read a room, save data |
| Registration | Plugin to emulator | Yes | What the plugin offers: commands, hooks, Wired boxes, tables |

**A hook cannot make calls.** It gets what it needs in the hook message and answers with a decision and a list of actions. So the emulator never has to serve a plugin while it waits for that plugin, and a game thread never waits on more than one message. A hook that wants more work done posts it to its own queue.

### 8.3 Events

- The emulator sends an event only to the processes that asked for it. An event nobody asked for is never built.
- Events go into a queue and one thread writes them to the plugin process. A game thread never waits for a plugin to read an event.
- **Order for one player.** Plugins get the events about one player in a fixed order: logged in, then rooms entered and left one at a time, then logged out.
  - A logout inside a room gives "left the room" first.
  - When an account logs in a second time, the first session ends for plugins before the new login is told.
  - A session that ends while it logs in is not told at all.
  - Entering a room without leaving the last one gives "left the room" for the last one first.
- **When an event is told.** A login is told when the client has all its welcome packets. A room entry is told when the client has the room. So the client can show what a plugin sends in answer.
- **Chat.** The chat event is for a line that the room saw, or that the other player of a whisper got. Chat commands and lines that a Wired stack hides give no event. A line is told between "entered" and "left" of that room, never outside. A line said in the moment the player leaves is not told.
- **Events about a player** are told only while plugins know the player as online: after "logged in" and before "logged out".
- **Steps.** A step is told when an avatar lands on a new tile, before a door tile sends the player out. It is lossy: it goes only to a plugin that takes events at that moment. It is never kept for a plugin that restarts, falls behind or waits for player rows, and each step that is not sent is counted. With fast walk, "from" and "to" can be up to three tiles apart. Nothing of a step is built when no plugin asked for steps.
- **Furni.** Placed, moved, rotated, picked up and used are told only for what a player does, with packets or the commands that pick up all furni. Furni that Wired, rollers or a game moves is not told; a ball or puzzle box that a player pushes is told as a move. A click that only walks the player to a furni is not a use: the use is told when the player arrives and uses it. A furni whose id does not fit the SDK id gives no event. A wall furni has no tile, so its tile is the emulator's x and y, and a wall move has the same tile in "from".
- **Purchase.** The amount is how many times the offer was bought; credits and points are the totals paid. A club offer has the club offer id. A gift is the purchase of the buyer.
- **Game score.** One event per team and room pass, with the last score of that team and the player whose action changed it last, or no player. It is told when the room pass ends and the room lock is free.
- **Locks.** An achievement level, a trade and a loaded room are told after the wallet, inventory or room loading locks are released.
- **A plugin that restarts.** Its events are kept and sent after the restart, in order, before new ones. A command of a player goes after the events that wait, so the plugin has heard of the player first.
  - When the owner restarts a plugin, the plugin first handles the events it already has, then it stops and saves. An event is sent to one process only: either the one that stops or the next one.
  - A command or client message for a plugin that starts or stops at that moment is not taken. The player can try again.
  - Commands and client messages that wait for a plugin have their own limit: 1,000, or the size of the event buffer when that is smaller. Commands and messages that the plugin process took and did not handle yet count too. One more is not taken. Events that wait do not count for this limit, and waiting commands and messages do not count as events that the plugin did not keep up with. A ready signal always waits: a client sends it once for each login and each start of the plugin, and does not send it again.
  - An event that was on its way when a process died is lost for a plugin without player data. A plugin with player data gets it again (see "Saved together").
  - A late event does not turn the list of players back. The list shows the present, so in the handler of a late logout the player may be online again. A late event about a player who logged out meanwhile still has the player's name and look.
  - A plugin that falls behind by more than the buffer (20,000 events) is stopped with the reason that it did not keep up. The owner starts it again. Events count from when they are sent until the plugin process has handled them: the process tells the emulator how many it has handled.
  - A plugin that has more than 200 events to handle gets no lossy events until it catches up. Each one that it does not get is counted as dropped.
- **Emulator shutdown** gives no logout events. Plugins get "save and stop" instead (section 11).
- Events are **reliable** (login, logout, purchase and most others) or **lossy** (step, and other events that fire many times per second). When a plugin process is slow or restarting, the emulator keeps reliable events in a buffer with a size limit and drops lossy ones, with a counter. If the buffer of reliable events would overflow, the plugin is stopped with the reason "overloaded". Nothing is lost in silence.
- **Saved together.** Reliable events carry a number. When the SDK runtime saves a plugin's changed data, it sends the number of the last event it has handled in the same message. The emulator stores the data and that number in one database transaction. After a crash of the plugin process the emulator sends again every event after the stored number. So data saved this way counts each event once: not zero times and not twice.
  - A save always holds all changed player data of the plugin, of every player. A save of one player alone would move the number past changes of other players that are not saved yet.
  - A save with many rows goes in several messages. The emulator stores nothing until the last one arrives, and then stores all rows in one transaction. One save can hold 64 MB at most.
  - Saves and row reads of one plugin run one after the other. A read waits for a save that is on its way, also for a save of a process that has ended. So a plugin never gets rows that are older than what it saved.
  - A save of a process that has ended and whose plugin has started again is not stored. A save that the plugin made before a save that is already stored is not stored either.
  - After a crash, the plugin also gets the rows of players who logged out while it was down, before the events about them are sent again.
  - A direct write with the query builder, made while the plugin handles an event, carries the event number and its position in the handler. The emulator applies each such write once. When the event is sent again after a crash, the write is skipped.
  - Commands, client messages and scheduled jobs are not events. Their writes are applied at once. For rewards they use a "once only" key (section 10).
- If the emulator itself crashes, events in its buffer and plugin changes since the last save are both lost. They are lost together, so the data stays consistent.

### 8.4 Few round trips

Calls across the channel are cheap, but thousands of them per second are not. The SDK is built so that plugin code needs few of them:

- **Events carry data.** A chat event holds the player's id, name and room, and the text. A purchase event holds the item and the price.
- **Snapshots.** One call returns a whole room as data: its furni, tiles and avatars.
- **Mirrors.** The SDK runtime in the plugin process keeps the public data of online players up to date from events, with the room they are in and whether they are idle. Reading `player.Name` is a local read.
  - Each plugin has its own list of players. It changes in the order of that plugin's events. So in a handler a player is as they were when the event happened, also when more has happened since.
  - The emulator sends the full list when a plugin process starts, and again when a plugin becomes active, after the events the plugin missed. No event about a player is sent while the list is read, so the list and the events after it fit together.
  - A player object that plugin code holds stays the same object for as long as the player is online.
  - Every event about a player and every full list has a number. A plugin process ignores a change that its last full list already includes.
  - Idle, waking up, and a new name, look, gender or motto are state updates, not SDK events. Every plugin process gets them in the order of the other events about the player, and the full list names the players who are idle. Nothing of a state update is built while no plugin process runs. An avatar that enters or leaves a room is awake.
- **Actions as data.** A Wired box or a furniture interaction gets its context in the hook message and answers with a list of actions ("teleport this avatar to this tile", "set this furni to state 2"). The emulator applies the list.
- **Batches.** Work on many furni (copy a room, place a stack) is one call with a list. A condition can be asked about many avatars in one hook.

## 9. How plugin code runs

**In the plugin process** there are two places where plugin code runs:

- **The plugin's queue (the default).** After-events, commands, scheduled jobs and message handlers run here, one at a time per plugin, from start to end. Handlers are `async` and can make calls. Plugin code here needs no locks.
- **Hook threads.** Hooks, Wired boxes and furniture interactions run here, because the emulator is waiting for the answer. They are synchronous, cannot make calls, and should be short. Several hooks can run at the same time.

**Order of calls.** The emulator runs the calls of a plugin at the same time, up to the limit for calls in flight. What a plugin tells a player is the exception: whispers, alerts, bubbles and client messages of one plugin process run one after the other, in the order in which the plugin sent them, so the lines of a reply never arrive mixed up.

State shared between the two is the plugin's own business. It is normal .NET code and may use locks, threads, timers, files and HTTP. A mistake there can only hang the plugin, never the server.

**In the emulator**, waiting on a plugin is always bounded:

- **Time limit per hook.** The game thread waits a short time (default 2 ms; a normal answer takes microseconds). Before it gives up, it checks once more if the answer has arrived, so a pause of the emulator itself is not blamed on the plugin.
- **The first answer of each hook.** .NET compiles a hook when it runs for the first time, and that takes more than 2 ms. So until the first answer of a hook has come after a plugin start, every question to it gets 100 ms and is not charged to the budgets. To keep that first answer short, a plugin makes its hook classes and compiles their code when it starts. On a very busy machine the first answer can still come late. Then the action goes through, unless the hook has `CancelOnError`.
- **One hook class, one question.** A plugin may have several hook classes for the same question. Each has its own priority and its own "cancel on error". The emulator asks them one by one, in one order with the hooks of other plugins.
- **Charged time.** A question is charged with the time it took, but never with more than its time limit. A game thread that wakes up late on a busy machine is not the plugin's time.
- **A hook that hangs.** The plugin process reports a hook that runs for 5 seconds, and the emulator replaces the process. A ping is answered by the threads that answer hooks, so a process whose hook threads all hang does not pass the ping. At most 1,024 questions wait in a plugin process; more are answered with "failed" at once.
- **A process that ended.** From the moment the channel closes, its plugins are treated as absent, also for "cancel on error". An answer that cannot be read is not used and ends the process, like every malformed message.
- **Skipped.** A hook without an answer is skipped: a filter hook gives no vote, an effect does nothing, and a Wired condition stops its stack without running any actions. A filter hook marked "cancel on error" cancels instead. A skipped hook is never an error for the game action: it cannot fail a packet or disconnect a player.
- **Stop waiting on a silent process.** After three timeouts in a row the emulator skips every hook of that process at once, until the process answers a ping (section 7.2). So a paused plugin process costs each game thread at most a few milliseconds once, not on every action.
- **Budgets.** All waiting on plugins in one room shares a budget per 50 ms. A question about what a player does in a room is also charged to that player's own budget, so one player who sends many requests cannot use up the time of the room. Hooks outside a room (login, purchase, room entry) use the budget of the player alone. All waiting on one plugin process, in all rooms together, shares one more budget. Without it, a slow plugin with boxes in many rooms could keep the few threads busy that run delayed Wired work for the whole hotel. When a budget is used up, the remaining plugin hooks in that window are skipped. This is counted and shown to staff. It protects against a slow plugin and against players who build very large Wired setups.
- **Where hooks run.** A hook runs where the game action runs. Some of these places hold the room lock, for example the room pass, Wired passes and furni actions. Others do not, for example a walk request and a chat text before Wired sees it. Phase 0 lists each hook point with the lock it holds.
- **Chat hook.** Plugins are asked after the chat command check, the mute and flood checks and the banned phrase check of the player's own text, and before the word filter. A text that a plugin changed is cleaned and filtered like the text of a player. An empty text stops the line. A banned phrase in a plugin's text stops the line too and is not counted against the player. The chat log keeps what the player typed.
- **Walk hook.** Plugins are asked for a click on a tile and for a click on a furni that makes the player walk to it. Walks that Wired, a teleporter or a staff command start are not asked.
- **Furni, purchase and room entry hooks.** Plugins are asked after the hotel's own checks have passed and before anything changes, so a plugin sees only an action that the hotel would allow, and a stopped action leaves no trace. Nothing of such a question is built when no plugin answers it.
  - Use: asked where the "used" event is told. A click that only walks the player to the furni is not asked; the use is asked when the player arrives. That question runs in the room pass, with the room lock held.
  - Place: asked for a furni from the inventory, a sticky note and a Builders Club furni, with the tile and the rotation that the player asked for. A wall furni has the tile of the "placed" event. A stopped furni stays in the inventory, and the player gets the error of a furni that cannot be placed there. A stopped sticky note gives no error, the same as a sticky note that the hotel refuses. A stopped Builders Club furni is not stored and does not count against the furni limit. A tent is noted in the room only after the plugins let it be placed.
  - Move: asked for a move or a turn with the move packets, not for furni that Wired, rollers, games or a push moves. A stopped furni goes back to its place on every screen, and the mover gets the placement error.
  - Purchase: asked for catalog offers, club offers and gifts, after the price check and before any currency is taken. For a club offer the balance is checked against the offer first, and for a Habbicon also that the player does not own it yet. The check that counts runs again later, under the wallet lock. The amount is how many times the offer is bought. A stopped purchase ends the buy dialog with a purchase error. A gift is asked while only the buyer's own gift purchases wait.
  - Room entry: asked after the door, ban and full room checks, before the player is in the room and before the "entered" event. A stopped entry closes the room like a refused entry. A teleport or hopper asks from the pass of the room that the player leaves.
  - A furni whose id or definition id does not fit the SDK is not asked about.
- **A reason for the player.** When a plugin stops a chat line, a walk or a furni action and gives a reason, the player gets the reason as a whisper. For a purchase or a room entry the player gets it as an alert, because the player may not be in a room.
- **Cause depth.** A call made while a plugin handles an event carries a depth. A write beyond the depth limit fails with an error. So two handlers cannot feed each other forever.
- **Debug mode.** A setting for development switches the time limits off, so an author can stop in a debugger.

Default limits (the owner can change them; phase 0 sets the numbers from measurements):

| Limit | Default |
|---|---|
| Hook, Wired box, interaction: time limit | 2 ms |
| Waiting on plugins in one room, per 50 ms | 4 ms |
| Waiting on plugins for one player outside a room, per second | 10 ms |
| Waiting on one plugin process in all rooms together, per 50 ms | 20 ms |
| Timeouts in a row before a process is skipped | 3 |
| Call from a plugin: time limit | 10 s |
| Calls in flight per process | 256 |
| Calls per second per plugin | 2 000 |
| A handler on the plugin's queue may run | 30 s |
| Largest message from a plugin | 256 KB |
| Messages from one player to plugins, per second. The ready signal and the error reports of the client do not count | 10 |
| Ready signals and error reports from one player, per minute | 10 each |
| Body of a message from a client part, to a client part | 8 KB, 64 KB |
| Events kept for one plugin (`EventBuffer`) | 20 000 |
| Player data is saved every (`PlayerDataSaveMs`) | 5 s |
| Open storage transactions per plugin, longest time | 4, 10 s |
| Storage statement time limit, storage connections | 5 s, 8 |
| Once-only keys are kept | 90 days |
| Cause depth | 8 |
| Memory per plugin process | 128 MB, and 32 MB more for each plugin in it |
| Scheduled jobs per plugin, shortest interval | 64, 250 ms |
| Log lines per minute per plugin | 600 |
| Plugin start | 30 s |

## 10. What a plugin may do

Every plugin can use the whole SDK. There is no permission list and no approval step: the owner chose to install the plugin.

Safety nets against mistakes, on by default:

- **Texts for a player.** A whisper from a plugin has at most 512 characters and an alert at most 4,096. A longer text is refused with "invalid". The reason of a hook that stops an action is cut at 512 characters.
- **Once only.** Every call that gives or takes currency, furni or badges carries a key from the plugin (for example `reward:42:level10`). The emulator performs one key only once, and keeps used keys for a set time (default 90 days). A plugin can mark a key to be kept for ever, for a reward that exists once per account. So a reward is not paid twice when a plugin is restarted and sees the same event again. A call with a used key answers "already done", which is not an error. So a plugin that crashed between the reward and its own record can finish the record. A second call with the same key waits while the first one still runs, so it never answers "already done" for something that then fails.
  - The emulator saves the key and the change in one transaction. If the hotel refuses the call or the transaction fails, the key stays free.
  - A key counts for the whole plugin, not for one player. A reward per player has the player id in its key.
- **Rate limits.** Calls that write have a generous rate limit, so a plugin in a loop cannot flood the database or the economy. The owner can change the limits.
- **Audit log.** Calls that give or take currency, furni or badges, and calls that kick, mute or ban, are written to a log with the plugin id (log category `Plugin.Audit`). The owner can see which plugin did what.
- **What a plugin uses.** The emulator records which parts of the SDK each plugin has used. `plugins info levels` shows it. The author declares nothing.
- **Permission keys.** A plugin declares the keys it reads: with `[PermissionKey]`, or as the key of a command. A key that starts with the plugin id is the plugin's own. It joins the key list of the hotel, and the owner gives it to ranks like any other key (also a number per rank for a key with a number). A key of the hotel can be declared too, to read it. The emulator sends each player's declared keys and numbers before the login event and again when they change. So `player.Has` and `player.Number` are local reads, and a hook may use them. A key that was not declared is refused. The rights of the players who are online also come with every full list of players, so a player who logs in while a plugin starts has rights from the start. A plugin still loads when the hotel cannot store its keys at that moment; the log says so, and no player has those keys until the next start.
- **Names.** A plugin command cannot take the name of a built-in command or of another plugin's command. A command name has 1 to 32 lower-case letters, digits and underscores. Names of Wired boxes, interactions, tables, settings and messages start with the plugin id. Settings and texts of plugins are stored under `plugin.<id>.<name>`, so they can never match a setting of the hotel.
- **Messages from players.** A message that a client sends to a plugin is checked for size and has a rate limit per player, before it reaches the plugin. A room copy never includes furni that can be exchanged for currency, or limited furni, unless the owner switches that on (`Plugins:CopyKeepsValuables` in `config.json`). It never includes furni with linked data, such as teleporters and trophies, Wired boxes, whose settings name furni of the source room, or Builders Club furni. The result counts all of them as left out. A room with a floor plan of its own gives the copy its own copy of that floor plan, so a later floor plan of one room does not change the other.
- **Checked values.** The emulator checks what a plugin sends like what a client sends. Furni: 1 to 100 per call, of a definition that the hotel gives as a gift (no teleporters, trophies or other furni with linked data). Look: up to 255 characters, gender M or F; a look with clothes the player may not wear is refused (`SetLookAsync` answers false). Motto: up to 38 characters, cleaned and filtered like the motto of a player. Effect: id 1 to 99,999, 1 second to 365 days; it joins the player's effects list like a purchase, and a player who owns it gets one more. Mute: 1 second to 365 days. Ban: 1 second to 100 years, reason up to 255 characters. Kick reason: up to 255 characters. Bubble: 1 to 512 characters, and an image that is empty or an http or https address. Ball: kick and dribble power 1 to 20, 60 to 2,000 ms per move, at most 32 states of at most 64 characters, weights at an avatar 0 to 100 with at least one above 0, 1 to 8 turns, a goal flash of 0 to 10 seconds. Furniture row: an item name with the plugin id as prefix, a public name of at most 56 characters, 1 to 32 tiles wide and long, and an interaction, ball or Wired box of the same plugin. State of a furni: any text of at most 64 characters for a furni of an interaction of the same plugin; for any other furni only a number below its count of states, as the Toggle State box gives it, and never on a Wired box.
- **Online only.** Look, motto, effects, kick and bubbles need the player online; otherwise the call answers "not found". Furni, mute, ban and the inventory count also work for a player who is offline. A change by a plugin gives the player no quest, achievement or reward progress, and does not count against the limits on how often a player may change the look or motto.
- **Clean errors.** A failed call gets a plain error code and a safe text. No detail of the emulator (SQL text, stack traces) crosses the channel.

Not in the SDK: login tickets, password hashes, email addresses, IP addresses, machine ids, room passwords, the emulator's configuration and database credentials. No plugin feature needs them.

## 11. Lifecycle

```
Found -> Checked -> Starting -> Active
                       |          |
   Rejected (bad file  |          +-> Restarting (crash, hang, memory, reload)
     or newer SDK)     |          +-> Stopped (owner)
   Failed (start threw)+          +-> Disabled (repeated failure)
```

- A plugin in the folder is enabled unless the owner disabled it. The owner's choices are stored in `plugins/state.json`, written to a temporary file and renamed. Enable, disable and reload read the current state and apply only the difference, so running them twice is safe.
- **Ledger.** Everything a plugin registers in the emulator (commands, hooks, Wired bindings, interaction bindings, tables, permission keys) is recorded per plugin. When the plugin stops or its process ends, the emulator removes the entries. The author removes nothing by hand. The Wired boxes, interactions and balls themselves stay, in the table `plugin_registrations`, so their furni keep their settings and their kind (section 12). Furniture rows that a plugin added stay in the table `furniture`. The table `plugin_records` notes for each of them which plugin and which installation made it, in the same transaction as the row.
- **Reload.** The owner replaces the file and runs `plugins reload levels`, or `plugins reload` for everything in the folder. Plus asks the plugins of that process to save, restarts the process, and loads the new files. Other plugins in the same process restart with it.
- **Shutdown.** Plugins get a "save and stop" message, with a time limit, before the database closes.

## 12. Memory

- The emulator never holds plugin code or plugin objects. It holds data: registrations in the ledger, buffered events, and calls in flight. All of it has limits and is removed with the plugin.
- A plugin process has a memory limit. Plus reads its memory use at intervals and shows it per process.
- Near the limit, Plus asks the plugins in that process to save and restarts it. A restart returns all memory to the system. No part of this depends on plugins cleaning up after themselves.
- **Wired boxes and interactions are bound, not owned.** A plugin Wired box is always a permanent box in the emulator that holds the saved settings and a binding to the plugin. When the plugin is not running, the box is skipped and keeps its settings. The emulator remembers every box name a plugin has registered, so the furni stays a Wired box also while the plugin is not loaded. A plugin box is matched on the interaction name only, never on the furni's item name. A furniture interaction is looked up by name each time it is used.

## 13. SDK - what an author writes

A complete small plugin:

```csharp
using Plus.Plugin.Sdk;

[PlayerData("progress")]
public sealed class LevelData
{
    public long Xp { get; set; }
}

public sealed class XpOnChat : IEventHandler<PlayerChatted>
{
    public ValueTask HandleAsync(PlayerChatted e, EventContext context)
    {
        e.Player.Data<LevelData>().Xp += 5;
        return ValueTask.CompletedTask;
    }
}

[Command("level", Description = "Shows your level", Permission = "levels.use")]
public sealed class LevelCommand : ICommand
{
    public ValueTask ExecuteAsync(CommandContext context)
    {
        var data = context.Player.Data<LevelData>();
        context.Reply($"You are level {data.Xp / 1000}.");
        return ValueTask.CompletedTask;
    }
}

public sealed class WalkRateLimit : IHook<PlayerWalkRequested>
{
    public void Handle(PlayerWalkRequested e)
    {
        if (e.SinceLastRequest < TimeSpan.FromMilliseconds(100)) {
            e.Cancel();
        }
    }
}
```

The SDK runtime finds these classes by their interfaces and attributes and registers them with the emulator. Constructor parameters come from the plugin's own container. The project is a normal class library that references the SDK NuGet package. `dotnet build` gives the DLL to put in the folder.

Extension points:

| Area | Shape | Runs on |
|---|---|---|
| Lifecycle | `PluginBase` with `Configure`, `StartAsync`, `StopAsync` | queue |
| After-events | `IEventHandler<T>`: login, logout, enter and leave room, chat, step, furni placed, moved, rotated, picked up, used, purchase, trade, achievement, game score, room loaded, client part ready | queue |
| Hooks | `IHook<T>` with `Cancel()` and changeable values: chat, walk, furni use, furni place and move, purchase, room entry. Ordered by a declared priority, then by plugin id | hook thread |
| Commands | `[Command]` + `ICommand`. Typed arguments, usage text made by the SDK. Each command has a permission key that the owner gives to ranks | queue |
| RCON commands | `[RconCommand("levels.top")]` + `IRconCommand`, so a website can talk to the plugin. The name starts with the plugin id and a dot. The command returns a text | queue |
| Scheduler | `[Schedule("00:05:00")]` + `IScheduledJob`, and normal .NET timers and tasks | queue |
| Players | Read public data. Send alerts, bubbles and whispers. Change look, motto and effects, with clothing checks. Give and take currency, furni and badges, also for a player who is offline. Kick, mute and ban | queue |
| Game data | Read furniture definitions: name, kind and the id that the client uses for the furni | queue |
| Wired | `[WiredEffect]`, `[WiredCondition]`, `[WiredTrigger]`. A box declares the context it needs (the actor, picked furni, avatars on and next to the tiles of picked furni, teams). A box with an avatar source field gets the avatars of the chosen source as actors: an effect runs and a condition is checked once per avatar. It gets the standard box settings (numbers, text, picked furni, delay) and the kind of event as a fixed name from `WiredEventKinds`, such as `walks_on_furni`. For its editor window it uses an existing editor, a described form, or its own editor in the client part (Volt plan, section 13). It answers with a result and a list of actions. A plugin can fire its own named trigger, and can raise the collision trigger of the core | hook thread |
| Furniture | `[FurniInteraction("levels_gate")]` with use, walk on, walk off, place, move. It answers with a list of actions. A plugin can also set the parameters of the emulator's own ball logic (speed, bounce, states) | hook thread |
| Furniture definitions | A plugin can declare the furniture rows for its boxes and interactions. The emulator adds them. Selling them stays the owner's choice | - |
| Rooms | Snapshots of a room: tiles and heights, avatars, furni and their states, teams and scores. Batch calls to place, move and pick up furni for a player. Create and copy rooms, change the owner of a room | queue |
| Storage | Tables declared in code, a narrow query builder, player data | queue |
| Settings and texts | Typed settings class with defaults, change event | any |
| Permission keys | Keys that the owner gives to roles (`levels.use`), also keys that carry a number per role (`wardrobe.max_looks`). The emulator only accepts keys from its own list today, so plugin keys must be added to that list while the hotel runs | - |
| Messages | `[Message("levels.state")]` data records, both ways, between the plugin and its client part. One packet pair of the emulator carries all plugin messages by name, so plugins need no packet ids. A message from the client can ask for an answer; a request number in the packet links the answer to the question. The event "client part ready" tells the plugin when the client part of a player can get messages | queue |
| Logging and metrics | `IPluginLog`, counters | any |
| Tests | A small fake emulator in the SDK, so an author can test handlers without a server | - |

Plugin Wired boxes are effects, conditions and triggers in this release.

**Player data.** A `[PlayerData]` class is one row per player in a plugin table. The SDK runtime in the plugin process manages it:

- It loads the row when the player logs in, before it gives any event, hook or command for that player to the plugin. Until then the plugin's hooks give no vote for that player. After a restart of the plugin process it loads the rows of all online players in one call.
- It tracks changes and saves changed rows a short time after a change, at logout, before a restart and at shutdown. Each save carries the event number (section 8.3).
- Load, events and the logout save for one player run in order on the plugin's queue. The row belongs to the queue. A hook that reads it must treat it as shared state.
- The same table is open to the query builder, for offline players and for top lists.

## 14. Storage and operating plugins

**Storage.** A plugin stores game data through SDK calls, and the emulator runs the queries. The plugin process gets no database login from Plus.

- A plugin declares tables in code: columns, key, indexes. The emulator creates them and applies additive changes (new table, new column, new index). Table names are `plg_<id>_<name>`. Nothing is ever dropped or changed: a column whose type changed, or a changed key, stops the plugin with a clear text.
- Column types: bool, int, long, double, text (255 characters, or `[MaxLength]`), UTC time, enum and the typed ids. Every column is `NOT NULL` with a zero default. Texts compare exactly: "Ann" and "ann" are different keys.
- **Player data.** A class with `[PlayerData]` is one row per player. The emulator reads the rows of a player and sends them before the login event, so the plugin has them when it hears of the player. The rows of the players who are online arrive before the plugin starts. Changed rows are saved every 5 seconds, at logout and when the plugin stops, always together with the event number (section 8.3). After the save that follows a logout the rows leave the memory of the plugin. A player who logs in again before that save keeps the rows that are in memory.
  - A hook can run in the first milliseconds after a login, before the rows of that player arrived. It then fails and is skipped. Events and commands always come after the rows.
  - When the rows of a player cannot be read, the login event waits and the read is tried again, first after 250 ms and then with longer pauses up to 5 seconds. The events behind it wait too. A plugin never hears of a player without the rows.
  - A row with a value that does not fit its column (a text that is too long, a number that is not finite) is left out of the save. The rows of the other players are saved. The plugin log names the player, the table and the reason once. The row goes with every later save, and is saved when its value fits. A save before a stop with an operation number takes all rows or none (section 9.5 of the [marketplace specification](marketplace-spec.md)).
- A transaction over the plugin's own tables is open for at most 10 seconds, and a plugin has at most 4 open at a time. What a plugin leaves open is rolled back when its process ends.
- Plugin storage has its own small connection pool and a statement time limit, so a plugin cannot use up the connections of the hotel. The rows of players are read and saved over a few connections of their own, so open transactions of plugins cannot hold them up.
- A change of a table at a start, such as a new index on a large table, has its own time limit (`StorageSchemaSeconds`, 15 minutes by default). If the plugin does not start in time because of it, the change still finishes, and the next start works.
- The query builder stays narrow on purpose: get by key, get many by key, range on an indexed column, top N, count, upsert, atomic add, delete, and a transaction over the plugin's own tables. It is not an object mapper and gets no joins. The emulator writes the SQL with parameters.
- A plugin reads host data through SDK calls such as `IPlayerDirectory`.
- On uninstall the owner chooses: keep the data of the plugin or delete it with `plugins purge`. The tables `plugin_purges` and `plugin_purge_items` hold the plan and each step that is done, so a purge that stopped halfway goes on after a restart.

Why not plain SQL from the plugin: the emulator can then save plugin data and the event position in one transaction (section 8.3), a plugin cannot break a host table by mistake, and plugins keep working when host tables change.

**Operating.**

- **RCON commands of plugins.** A website runs one with the JSON request format of RCON: `{"secret": "...", "command": "levels.top", "parameters": ["10"]}`. The answer is `{"status": 0, "message": "ok", "result": "<text of the plugin>"}`. A command that fails answers `status` 1 with `internal_error`, and a plugin that is not running at that moment answers `busy`, also while its process starts again. A command of the hotel always wins over a plugin command, and the plugin id in the name keeps plugins apart. The limits are those of RCON: at most 8 parameters, no colon and no line break in a parameter. The plugin has 5 seconds to answer, with at most 32,000 characters.
- **Console and RCON:** `plugins list`, `info`, `enable`, `disable`, `reload`, `restart`, `forget`. `plugins forget <id>` removes the kept Wired boxes, interactions and balls of an uploaded plugin that the owner took out of the folder; it refuses while the plugin runs. The console and RCON have it; the chat command in the game does not. Over RCON the JSON request `{"secret": "...", "command": "plugins", "parameters": ["list"]}` answers with the lines in `result`. The chat command `:plugins` in the game can list, show, disable and restart. It needs the key `command.plugins`, which the owner role gets. Switching a plugin on and reading the folder again stay with the console.
- **Operations for Plus Manager:** `plugins status`, `stop`, `start` and `cancel`. Each command that changes something carries a number, and the status says how it went. The console and RCON have them, and RCON only when `Rcon:Secret` is set. The chat command does not have them. The page [RCON commands](authors/rcon-commands.md#operations-with-a-number) has the format.
- **Delete the data of a plugin:** `plugins purge` with `estimate`, `plan`, `run`, `cancel` and `status`, on the console and over RCON with a secret. It deletes what the records name for one installation and nothing else points at. The rule is in section 11 of the [marketplace specification](marketplace-spec.md), and the page [RCON commands](authors/rcon-commands.md#delete-the-data-of-a-plugin) has the format.
- **Info for one plugin:** state, version, process group, the SDK parts it uses, everything it registered, calls, failures, timeouts, skipped hooks, slowest handlers, memory of its process, dropped events, restarts. Today it shows the state, the process, calls, failed handlers, hooks (answered, late, skipped), dropped events, client messages and commands.
- **Logs:** each plugin has its own log category. Output of the plugin process is captured.
- **Audit log:** state changes of plugins, and the calls named in section 10.

## 15. Limits of this design

| Limit | Why | What reduces it |
|---|---|---|
| A plugin is trusted code. It runs as the same operating system user as the emulator and could read the config file or change files. Plus does not protect a hotel from a plugin that is written to do harm | Decision of this project: the owner chooses which plugins to trust | Install plugins from sources you trust. Lock-down by the operating system can be added later |
| A call into a plugin costs microseconds, not nanoseconds | It crosses a process boundary | Events carry data, snapshots, mirrors, actions as data, batches |
| A game thread waits for a hook answer | The answer comes from another process | Time limit per hook, stop waiting on a silent process, budgets |
| A slow or stopped plugin means its hooks are skipped, also safety hooks | A hotel that cannot chat or walk is worse | Notice to staff, counters, quick restart |
| Each plugin process costs 60 to 100 MB | A .NET process has a base size | `single` mode by default |
| In `single` mode a crash of one plugin restarts all plugins | They share one process | `perPlugin`, or "run alone" for one plugin |
| A hook cannot ask the emulator for more data | The emulator does not serve calls while it waits | Boxes declare the context they need; mirrors; post work to the queue |
| Plugin boxes are effects, conditions and triggers only | The other kinds reach deep into the Wired engine | Later |
| A plugin cannot change emulator internals that the SDK does not cover | That is the boundary | Add the missing feature to the SDK or to the emulator |

## 16. Changes in Plus and delivery

Changes in the emulator:

- Remove plugin loading from `Program.cs` and delete `IPlugin`, `IPluginDefinition`, `PluginLoadContext`, `PluginsCache` and `PluginExample`.
- The plugin manager: reads manifests, stages plugins, starts and watches plugin processes, owns the channel, the ledger, the limits and the state file.
- `CommandManager` and the RCON command list: add and remove with an owner; no shadowing.
- Event and hook points at the action sites (login, room entry, chat, walk, furni actions, purchase and so on). Each is a small change with a test. This is the largest amount of work in the emulator.
- Wired: a proxy box for effects, conditions and triggers; registry entries that plugins can add under their id prefix and that the emulator keeps while the plugin is not loaded; a "skipped" result for a condition; a named plugin event kind for triggers; the action list that a box returns, applied through the engine's own way to publish changes. The Wired engine is the most complex area; phase 0 writes its design note, because the SDK depends on it.
- Furniture: a lookup by interaction name before the enum switch in `ItemInteractorFactory`, a refresh of the item definitions when a plugin adds a name while the server runs, and parameters for the ball logic. The walk-off step is called when an avatar leaves a tile, the walk steps for Wired moves (for plugin interactions only), and the move step for a move by a player. A ball from a plugin is a furni of the kind `Football` with the plugin's numbers, so the room map registers it like the built-in ball. A goal is an event for plugins, `BallScored`. Furniture rows from `[FurniDefinition]` go into the table `furniture` when the hotel has no furni with that item name.
- Rooms: each call uses the hotel service that does the same thing for a player (placement, pick-up, room creation, the room data loader, the summon of staff), and two new services do a room copy and an owner change. Room work runs on the room's own pass (`Room.RunFastPass`), one furni of a batch per pass, so a call never holds a room for long. A batch has 1 to 100 furni; the player must be online and in the room. A snapshot holds at most 1 MB; a larger room answers with an error, not a cut list.
- One packet pair for plugin messages in a custom range, with its entries in the revision maps, and the same pair in Volt. Outgoing packets get a way to write a block of bytes. The plugin packets are marked as client extension packets, so a client of another kind never gets them. An older Volt without plugin support ignores them. The pair is packet 4090 in both directions, in the range `client_extensions`. [Client messages](client-messages.md) gives the byte layout, the JSON rules and the messages of Volt.
- For the client parts in Volt: the ready signal and its event; the list of active plugins with their `messages` number and a start counter, sent to a client after login, also when it is empty, and again when a plugin starts or stops; the error reports of client parts, counted for the plugins the emulator knows; and the list of Wired editors. The emulator remembers which client parts of a player are ready, and gives the event "client part ready" again after a restart of the plugin process. The emulator does not store or serve client files and themes.
- Installers: the `plugins` folder of the emulator is added to the backup.
- Settings, texts and permission keys: registration with an owner prefix.
- Database: table changes per plugin, a small separate pool for plugin storage, the table of used "once only" keys, the stored event numbers.

Phases. Each ends with tests that pass, and each can merge on its own. There is one public release, after the last phase.

| Phase | Content | Proof | Size |
|---|---|---|---|
| 0. Paper SDK and spikes | The SDK as signatures. The eight reference plugins and a battle pass written against them, the ball and the collision box first. A working spike of the channel with real message sizes. The Wired design note. The open points of section 16.1 | The examples compile against the SDK. The channel meets a speed target on one slow core with 16 rooms calling at once | medium |
| 1. Plugin process and core | `Plus.PluginHost`, channel, handshake, manifest reading and staging, process groups, restart handling, ledger, state file, console and RCON commands. Extension points: lifecycle, commands, scheduler, settings, texts, logging. The old plugin API is deleted | Fault tests: a plugin that throws, hangs, overflows the stack, calls `FailFast`, eats memory, sends bad messages, floods calls, fails at start. The emulator stays up and keeps its tick time in each case | large |
| 2. Events, hooks, entities | Event and hook points, reliable and lossy events, player mirrors, room snapshots, time limits and budgets, cause depth, rate limits, player calls | Walk rate limit and chat prefix as example plugins. A paused plugin process test: rooms keep their tick time | large |
| 3. Storage | Tables, query builder, player data saved together with the event number, permission keys, "once only" keys, audit log | Level system and wardrobe as example plugins. A crash at every step of a save neither loses nor doubles XP | medium |
| 4. Wired, furniture, rooms | Proxy boxes, action lists, the skipped result, interactions, furniture definitions, ball parameters, room writes, batches | Team teleport and collision boxes, a custom ball, stack copy and room copy as example plugins | large |
| 5. Messages and author tools | Client messages with the Volt packet pair, RCON commands from plugins. Project template, NuGet package, the fake emulator for tests, documentation | The server part of a battle pass, with its client part from the Volt plan. A new author builds, tests and loads a plugin from the docs alone | medium |

Definition of done for the release: the level system, room copy, stack copy, custom ball, walk rate limit, collision and team Wired, and wardrobe plugins run as drop-in plugins, with no reflection into the emulator, no SQL on host tables and no copy of core code. Every fault test of phase 1 still passes.

### 16.1 Open points that phase 0 settles

Each point has a direction in this document. Phase 0 proves it with code or a short design note, and changes the spec where the proof says so.

1. **Channel.** The transport on each operating system, many hooks at the same time, the generated message code, flow control, waiting with a short time limit on Windows, and the numbers of section 9 measured on one slow core.
2. **How the plugin host ships.** Settled: the emulator starts its own executable in plugin host mode. What is left is to measure the memory of that process on a release build.
3. **Events saved together with data.** The stored event number, saves of all changed data, direct writes that are applied once, the buffer limits, and the order of events across a restart.
4. **Wired.** Proxy boxes, kept registry entries, what a box can declare as context, the action list, the skipped result, the named event kind and the core collision trigger. Also the places in the engine that accept only built-in boxes today: the editor data, the stored box settings and the check for silent boxes. A plugin box is found by its interaction name only.
5. **Player data.** Change tracking, the order of load, events and save per player, a new login during a save, and the rule for hooks that read it.
6. **SDK surface.** The eight reference plugins and the battle pass decide what is missing.

Later, after the release: lock-down of the plugin process by the operating system and a permission list for hotels that want it, plugin-to-plugin messages, package signatures and remote install, Wired selectors, addons and variables, bots and pets, catalog pages, achievement definitions.

## 17. Decisions for the project owner

Decided:

- Plugins are prebuilt DLLs that the owner puts in the folder. There is no approval step and no permission list.
- Plugins run in a separate process.
- A plugin is trusted code. Plus protects against plugin bugs, not against a plugin that is written to do harm. This is the same on Windows and Linux.
- One release with everything.
- The old plugin API is deleted.
- Volt gets plugins and themes too. They sit in the Volt folder. The emulator handles only its own plugins and the messages. The [Volt plan](volt-plugins-and-themes-plan.md) describes them.
- There are no plugins that run inside the emulator. Nobody uses the old plugin API, so it is removed without a replacement of that kind. Features that the SDK lacks are added to the SDK.

No decision is open.
