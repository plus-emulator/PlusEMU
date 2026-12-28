# RCON commands

An RCON command lets a website talk to the plugin, for example to show a top list. Mark a class with `[RconCommand]` and implement `IRconCommand`. It returns a text:

<!-- sample: docs/plugins/authors/samples/Guide/Jobs.cs#rcon -->
```csharp
[RconCommand("guide.points")]
public sealed class PointsRcon(IStorage storage) : IRconCommand
{
    public async ValueTask<string> ExecuteAsync(IReadOnlyList<string> arguments, CancellationToken cancellation)
    {
        if (arguments is not [var text] || !int.TryParse(text, out var id)) {
            return "Give one player id.";
        }

        var row = await storage.Table<PointsRow>().GetAsync(new PlayerId(id));

        return (row?.Points ?? 0).ToString(System.Globalization.CultureInfo.InvariantCulture);
    }
}
```

## How a website runs it

The website sends the normal RCON request of the hotel:

```json
{"secret": "...", "command": "guide.points", "parameters": ["42"]}
```

The answer has the text of the plugin in `result`:

```json
{"status": 0, "message": "ok", "result": "17"}
```

- When the command throws, the answer has `status` 1 and `internal_error`. The error goes to the plugin log, not to the website.
- When the plugin is not running, the answer is `busy`.

## The `plugins` command over RCON

The owner's `plugins` command works over RCON too. The answer has the lines that the console shows, in `result`:

```json
{"secret": "...", "command": "plugins", "parameters": ["info", "guide"]}
```

```json
{"status": 0, "message": "ok", "result": ["Guide (guide), version 1.0.0", "State: Active", "..."]}
```

RCON can use every word of the console command: `list`, `info`, `enable`, `disable`, `reload`, `restart` and `forget`. A request with words that the command does not know answers `status` 1 and `invalid_payload`, with the usage in `detail`.

## Operations with a number

Plus Manager installs and updates plugins with four more words. A plugin does not need them. The server console has them too. The chat command `:plugins` does not. Over RCON they need a secret: without `Rcon:Secret` the answer is `status` 1 and `secret_required`.

| Command | What it does |
|---|---|
| `plugins status <id>` | Changes nothing. |
| `plugins stop <id> <operation>` | Stops the plugin. It stays off until a start, a cancel, or `enable` or `reload` of the owner, also when another plugin is loaded again. |
| `plugins stop <id> <operation> now` | Ends the process at once and does not call the plugin. |
| `plugins start <id> <operation>` | Reads the folder and the start list again and starts the plugin. It also takes back a `disable` of the owner, before the process starts. |
| `plugins start <id> <operation> after <stop>` | The same, but only when the stop with that number still holds. |
| `plugins cancel <operation>` | Ends an operation that waits. After a stop of a plugin that ran, the emulator reads the folder and the start list again and starts the plugin when the list allows it. That is also so after a start that failed. |

How the commands meet each other:

- The emulator takes the commands in the order in which it got them.
- A start that is refused before a process got the files ends no stop. The stop still holds and keeps its result. That is the same for `enable` and `reload`.
- A second stop takes over the first. A start then names the second stop, and the plugin comes back when the stop that holds last is cancelled.
- A start is `done` when the process runs and the plugin is `Active`. A cancel that comes before that ends the process.

The caller makes the number of an operation: 1 to 64 letters, digits and hyphens. Use each number once. A number that the emulator knows changes nothing, whatever command it comes with. The answer then says how that operation is now. The emulator keeps the last 256 finished operations of each plugin, and forgets older ones. It never forgets an operation that runs or a stop that holds.

The answer comes at once, before the work is done. Ask for the status until `result` is no longer `running`. Every answer has the same fields. Over RCON it is an object in `result`, and in the console it is one line:

```json
{"id": "fishing", "boot": "c41d5e0f9a2b7788", "operation": "5d0e", "result": "done", "reason": "", "state": "Active",
 "version": "1.1.0", "files": "sha256:9f2c...", "messages": 1, "start": 42, "restarts": 0, "ran": true,
 "savedEvent": 18233, "doneEvent": 18251, "refused": [], "sdk": "1.8"}
```

| Field | What it says |
|---|---|
| `boot` | A new value at every start of the emulator. When it changes, the emulator has forgotten all operations. |
| `operation` | The number of the operation: the one you sent, or the last one of the plugin for `status`. It is empty when there is none. |
| `result` | `running`, `done`, `failed`, `ended` or `cancelled`. `ended` means that it was done and is no longer true, for example a stop after which the plugin started again. |
| `reason` | Why an operation failed or ended, or the detail of the state. |
| `state` | A state from [When a plugin fails](failures.md#the-states), or `Unknown` when the emulator has not seen a plugin with this id. |
| `version`, `files`, `messages` | What the last process of the plugin got. `files` is the hash of those files. Before the first process, `files` is empty and the others come from the plugin folder. |
| `start` | Goes up each time the plugin is started. It stays the same when the emulator restarts the process after a crash. |
| `restarts` | How many times the process ended and was started again. |
| `ran` | True when a process got the files of the plugin after the operation began. |
| `savedEvent` | The last event of a save that the database took whole. It is 0 until the first such save after a start of the emulator. |
| `doneEvent` | The last event that the plugin is known to have finished. |
| `refused` | Always empty for now. |
| `sdk` | The SDK version of the emulator. |

A cancel with a number that the emulator does not know answers with an empty `id` and an empty `operation`.

## Rules

- The name starts with the plugin id and a dot, such as `guide.points`. After that come lower-case letters, digits, `_` and `.`. The whole name has at most 64 characters. A name that breaks the rule is not added, and the plugin log says why.
- A command of the hotel with the same name always wins.
- The website sends at most 8 parameters. A parameter has no colon and no line break.
- The command runs on the plugin's queue. It has 5 seconds, and its text has at most 32,000 characters.

## Test an RCON command

`hotel.RconAsync(name, parameters)` runs the command. See the test in [Scheduled jobs](scheduled-jobs.md).
