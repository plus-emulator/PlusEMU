# Limits

The emulator limits what a plugin may use, so one plugin cannot slow down the hotel. These are the defaults. The owner can change most of them in the `Plugins` part of `Config/config.json`.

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
| A text for `IWordFilter.CheckAsync` | 4,096 characters, and 1 MB for the answer. A larger one is refused with `CallError.Invalid`. |
| Readers of one `IWordFilter.HideForAsync` | 500. The text has at most 4,096 characters, and the answer at most 1 MB. A larger call is refused with `CallError.Invalid`. |
| The name and the texts of one catalogue page | 1 MB together. With a larger page, `PagesAsync` is refused with `CallError.Invalid`. |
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
