# Limits

The emulator limits what a plugin may use, so one plugin cannot slow down the hotel. These are the defaults. The owner can change most of them with the [settings](#settings-of-the-owner).

## Time

| What | Limit |
|---|---|
| One answer of a hook, a Wired box or a furni interaction | 2 ms. The first answer of each hook after a start gets 100 ms. |
| All hook answers in one room | 4 ms per 50 ms |
| All hook answers for one player outside a room | 10 ms per second |
| All hook answers of one plugin process | 20 ms per 50 ms |
| Late hook answers in a row, before the hooks of the process are skipped | 3 |
| A hook that hangs, before the process is replaced | 5 seconds |
| A handler on the queue, before it counts as stuck | 30 seconds |
| One call to the emulator | 10 seconds |
| The wait of one call for a room that is busy | 5 seconds |
| One storage query | 5 seconds |
| One transaction | 10 seconds |
| One RCON command | 5 seconds |
| `StartAsync` | 30 seconds |
| Shortest time between two runs of a job | 250 ms |
| The answer for a photo | 0.5 seconds |

A question about what a player does in a room counts for the room and for the player. A purchase and a room entry count for the player alone. A Wired box counts for the room. All of them count for the plugin process too.

When a time budget is used up, the other hooks in that time are skipped. A skipped hook never stops the action of the player, unless it has `CancelOnError`. A skipped Wired condition stops its stack. See [Wired boxes](wired.md).

The plugin makes its hook classes when it starts, so the first answer is short. On a very busy machine the first answer can still come late. Then the action goes through, unless the hook has `CancelOnError`.

## Amounts and sizes

| What | Limit |
|---|---|
| Calls per second of one plugin | 2,000 |
| Calls that wait at the same time in one process | 256 |
| One message from the plugin to the emulator | 256 KB |
| Events that the emulator keeps for one plugin | 20,000 |
| Commands and client messages that wait for one plugin, for example while its events wait for the database | 1,000, or the event limit when that is smaller. One more is not taken. Events that wait do not count, and a ready signal always waits. |
| Memory of one plugin process, .NET included | 128 MB, and 32 MB more for each plugin in it. The owner can change both with `MemoryLimitMb` and `MemoryPerPluginMb`. |
| Log lines per minute of one plugin | 600 |
| Console output of the plugin process | 300 lines per minute, 4,096 characters per line |
| Rows of one query, keys of one `GetManyAsync` | 1,000 |
| The rows of one query answer | 1 MB together. A larger answer is refused with `CallError.Invalid`, so ask for fewer rows. |
| Open transactions of one plugin | 4 |
| A text column | 255 characters, or up to 16,000 with `[MaxLength]`. A text key or a text column with `[Index]`: at most 191, so it needs `[MaxLength]`. |
| Profiles in one `ProfilesAsync` | 500 |
| Furni in one gift | 1 to 100 |
| A once-only key is kept | 90 days, or for ever with `OnceKey.Forever` |
| An RCON answer | 32,000 characters |
| A whisper, an alert of `IPlayer` | 512 characters, 4,096 characters. A longer text is refused with `CallError.Invalid`. |
| The reason of a hook that stops an action | 512 characters. A longer reason is cut. |
| Furni in one batch of the rooms API | 1 to 100 |
| Temporary avatars in one batch, in one room, in the hotel | 1 to 100, 2,000, 4,000 (a horse counts as one) |
| A room snapshot | 1 MB, about 10,000 furni |
| A room name | 3 to 25 characters |
| RCON parameters | 8, with no colon and no line break |
| A message from a client part, to a client part | 8 KB, 64 KB |
| Messages from one player to plugins | 10 per second |
| A permission key | 64 characters |
| A command name | 1 to 32 lower-case letters, digits and underscores |
| A Wired box name | 1 to 64 lower-case letters, digits and underscores, starting with the plugin id and `_` |
| Fields of a Wired box | 24. Number slots 0 to 15, a text of up to 1,000 characters, 1 to 20 picked furni |
| Actions in one answer of a Wired box or a furni interaction | 256 |
| Numbers of a ball | See [Furniture from plugins](furniture.md#balls) |
| A furniture row | A public name of up to 56 characters, 1 to 32 tiles wide and long |

## Settings of the owner

These settings are in the `Plugins` part of `Config/config.json`. A setting that is not in the file has its default. "In the file" says which settings the file of a new hotel has. The emulator reads them when it starts.

| Setting | Default | In the file | What it does |
|---|---|---|---|
| `Enabled` | `true` | yes | `false` switches all plugins off. |
| `Directory` | `plugins` | yes | The plugins folder. |
| `StartList` | `../marketplace/managed.json` | yes | The start list that Plus Manager writes for marketplace plugins. The path starts in the plugins folder. See [Prepare a hotel for the marketplace](../hotel-setup-for-the-marketplace.md). |
| `Mode` | `single` | yes | `single` runs all uploaded plugins in one process. `perPlugin` gives each one its own. A marketplace plugin always has its own process. |
| `MemoryLimitMb` | `128` | yes | The memory of one plugin process. |
| `MemoryPerPluginMb` | `32` | no | The memory that a process gets on top for each plugin in it. |
| `StartSeconds` | `30` | no | The time for `StartAsync`. |
| `StopSeconds` | `10` | no | The time for each save of a stop, and for the process to end. |
| `QueueStuckSeconds` | `30` | no | After this time a handler counts as stuck, and its process is replaced. |
| `CallsPerSecond` | `2000` | no | Calls per second of one plugin. |
| `CallsInFlight` | `256` | no | Calls that wait at the same time in one process. |
| `LargestMessageKb` | `256` | no | The largest message from a plugin to the emulator. |
| `LogLinesPerMinute` | `600` | no | Log lines per minute of one plugin. |
| `PlayerDataSaveMs` | `5000` | no | How often a plugin saves the player data that changed. |
| `EventBuffer` | `20000` | no | The events that the emulator keeps for one plugin. |
| `FirstRestartDelayMs` | `500` | no | The wait before a process that ended starts again. It doubles each time. |
| `LongestRestartDelayMs` | `30000` | no | The longest wait before a process starts again. |
| `HookMicroseconds` | `2000` | no | The time for one answer of a hook. |
| `RoomHookBudgetMicroseconds` | `4000` | no | The time for all hook answers in one room, per 50 ms. |
| `PlayerHookBudgetMicroseconds` | `10000` | no | The time for all hook answers for one player outside a room, per second. |
| `ProcessHookBudgetMicroseconds` | `20000` | no | The time for all hook answers of one process, per 50 ms. |
| `HookTimeoutsBeforeSkip` | `3` | no | Late hook answers in a row, before the hooks of the process are skipped. |
| `PingSeconds` | `5` | no | A process that does not answer in this time is replaced. |
| `StoragePoolSize` | `8` | yes | The database connections for the storage of all plugins. |
| `StorageStatementSeconds` | `5` | yes | The time for one storage query. |
| `StorageSchemaSeconds` | `900` | no | The time for one change of a plugin table when a plugin starts. |
| `OnceKeyDays` | `90` | no | How long a once-only key is kept. |
| `ClientMessagesPerSecond` | `10` | no | Messages that one player may send to plugins. |
| `Debug` | `false` | no | `true` switches the time limits off, for a debugger. Never use it in a live hotel. |
| `CopyKeepsValuables` | `false` | no | `true` lets a room copy keep limited furni and furni that can be exchanged for currency. |

The 5 minutes after which a stop ends by itself are fixed. There is no setting for them.

## What a hook may not do

- Make a call. A call fails the hook, also when the hook does not wait for it or catches its error. The hook's answer is then dropped, and the failure is in the log. The build warns with `PLUS0001`.
- Wait for something, such as a lock that the queue holds for a long time, a file or the network.
- Run long. Hand slow work to `IPluginQueue`.

A hook may read player data, settings, texts and permission keys.

## Checked values

The emulator checks what a plugin sends as it checks what a player sends:

| Call | Rule |
|---|---|
| `SetLookAsync` | A look of up to 255 characters and the gender `M` or `F`. It answers false when the player may not wear the clothes. |
| `SetMottoAsync` | Up to 38 characters. The hotel filters it like a motto of a player. |
| `GiveEffectAsync` | An effect id from 1 to 99,999, for 1 second to 365 days. |
| `MuteAsync` | 1 second to 365 days. |
| `BanAsync` | 1 second to 100 years, with a reason of up to 255 characters. |
| `KickAsync` | A reason of up to 255 characters. |
| `BubbleAsync` | 1 to 512 characters, and an image that is empty or an `http` or `https` address. |

A value that breaks a rule throws `PluginCallException` with `CallError.Invalid`.
