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

## Rules

- The name starts with the plugin id and a dot, such as `guide.points`. After that come lower-case letters, digits, `_` and `.`. The whole name has at most 64 characters. A name that breaks the rule is not added, and the plugin log says why.
- A command of the hotel with the same name always wins.
- The website sends at most 8 parameters. A parameter has no colon and no line break.
- The command runs on the plugin's queue. It has 5 seconds, and its text has at most 32,000 characters.

## Test an RCON command

`hotel.RconAsync(name, parameters)` runs the command. See the test in [Scheduled jobs](scheduled-jobs.md).
