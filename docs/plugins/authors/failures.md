# When a plugin fails

A plugin cannot stop the hotel. Its code runs in a separate process. When something goes wrong, the hotel goes on, and the owner sees what happened.

## What the owner sees

In the server console:

- `plugins list` shows each plugin with its id, version and state.
- `plugins info <id>` shows one plugin: its state and the reason, its process, its calls and failed handlers, its hooks, dropped events, client messages and commands.

In the log of the emulator:

- Each plugin has its own log category, `Plugin.<id>`. `IPluginLog` writes there.
- A failed handler is written there with its error, as `<what> failed: <error>`.
- Gifts, takes, kicks, mutes and bans are in `Plugin.Audit`.

## The states

| State | Meaning | What to do |
|---|---|---|
| `Active` | The plugin runs. | Nothing. |
| `Starting` | The plugin starts. | Wait. |
| `Restarting` | The plugin process ended or is replaced. The plugin comes back on its own. | Wait. |
| `Rejected` | The file cannot be used, for example a bad `plugin.json` or a plugin that needs a newer SDK. The detail says why. | Fix the file and run `plugins reload`. |
| `Failed` | The plugin could not start. The detail has the error. | Fix the plugin, then `plugins reload <id>`. |
| `Disabled` | The emulator switched the plugin off after repeated failures. | Fix the plugin, then `plugins enable <id>`. |
| `Stopped` | The owner switched the plugin off. | `plugins enable <id>`. |

## What happens on each kind of failure

- **A handler throws.** The emulator counts it as a failed handler and writes it to the log. The plugin goes on. For a command, the player gets "Something went wrong with this command."
- **A hook throws or is late.** The hook is skipped, or the action stops when the hook has `CancelOnError`. After three late answers in a row, the emulator skips all hooks of that process until it answers again.
- **A handler runs for 30 seconds.** It counts as stuck. The emulator restarts the plugin process and counts it against the plugin.
- **A hook runs for 5 seconds.** The emulator replaces the plugin process.
- **The plugin process ends**, for example on a crash or too much memory. The emulator starts it again, with a growing pause. It keeps the events and sends them after the start.
- **The same plugin ends its process twice in 10 minutes.** The emulator switches it off: `Disabled`.
- **`StartAsync` throws or takes more than 30 seconds.** The plugin is `Failed`.
- **A start of a table fails**, for example when a column changed its type. The plugin is `Failed`, and the detail names the column.

## While a plugin is down

- Its hooks are not asked.
- Its commands answer "This command is not available right now."
- Events wait and come after the restart.
- After the restart the plugin gets the list of players who are online.

## Find the cause

1. Run `plugins info <id>` and read the state and the detail.
2. Search the log for `Plugin.<id>`.
3. Write a test with the fake hotel that does the same steps. By default the test throws the error of the plugin code. See [Testing with the fake hotel](testing.md).
4. For a debugger, set `"Debug": true` in the `Plugins` part of `Config/config.json`. The emulator then switches the time limits off. Never use it in a live hotel.
