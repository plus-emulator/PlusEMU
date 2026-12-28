# When a plugin fails

A plugin cannot stop the hotel. Its code runs in a separate process. When something goes wrong, the hotel goes on, and the owner sees what happened.

## What the owner sees

In the server console:

- `plugins list` shows each plugin with its id, version and state.
- `plugins info <id>` shows one plugin in lines like these:

  ```
  Guide (guide), version 1.0.0
  State: Active
  Process: plugins, process id 4242, restarts 0
  Calls: 120, failed handlers: 1
  Hooks: answered 3000, late 2, skipped 5. Events dropped: 0
  Events: 0 wait to be sent, 3 are sent and not saved yet
  Events in the plugin process that wait to be handled: 0
  Client messages: number 0, client parts ready 0, in 0, out 0, dropped 0, ready refused 0
  Client errors: 0
  Commands: givepoints, hello, toppoints
  File: plugins/guide.dll
  ```

| Line | What it tells you |
|---|---|
| `Calls`, `failed handlers` | How many calls the plugin made, and how many times its code threw. |
| `Hooks` | Answers that came in time, answers that came too late, and questions that were not asked because the plugin was down or silent or a time budget was used up. |
| `Events dropped` | Step events that were not sent, because the plugin did not take events at that moment or had more than 200 events to handle. Also events that did not fit in the buffer while the plugin still handled the events from before its start. |
| `Events ... wait to be sent` | Events that wait for the plugin, for example while it restarts. |
| `Events ... not saved yet` | Events that the plugin got, and that its next save of player data confirms. After a crash the emulator sends them again. |
| `Events in the plugin process` | Events that the plugin process has and has not handled yet. A plugin that falls behind by more than the buffer is stopped. |
| `Client messages`, `Client errors` | See [Messages to the client part](client-messages.md). |

`plugins forget <id>` removes the kept Wired boxes, furni interactions and balls of an uploaded plugin that the owner took out of the folder. It refuses while the plugin runs, and the chat command `:plugins` does not have it. See [Wired boxes](wired.md). For a marketplace plugin, `plugins purge` deletes all its data. See [Uninstalling a plugin](uninstalling.md).

Plus Manager uses `plugins status`, `stop`, `start` and `cancel`. They work in the server console too. See [Operations with a number](rcon-commands.md#operations-with-a-number).

The same `plugins` commands work over RCON. See [RCON commands](rcon-commands.md).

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
| `Stopped` | The owner or Plus Manager switched the plugin off, or an update ended and no version may run. The detail says which. | `plugins enable <id>`. |

## When a marketplace plugin does not start

Plus Manager writes a start list for the plugins that it installs. The emulator reads the list before each start and starts only what the list allows. The console cannot start more than that. The detail says why a plugin does not start:

| Detail | What to do |
|---|---|
| The start list says that this plugin is off. | Switch the plugin on in Plus Manager. |
| The start list blocks this plugin. | Leave it off. Plus Manager shows the reason. |
| The start list is missing. The start list is broken. The start list does not name this plugin. | Open Plus Manager. It writes the list again. |
| The plugin folder has no .managed marker. The .managed marker is broken. The .managed marker does not agree with the start list. | Open Plus Manager. It writes the marker again. |
| The plugin files are not the files that the start list names. | A file in the folder was changed, added or removed. Install the plugin again in Plus Manager. |
| The plugin folder holds a link. The plugin folder holds a special file, such as a pipe. The name of a file in the plugin folder is not valid text. | Install the plugin again in Plus Manager. |
| The new version ran, and the version before it may not be able to use its data. | An update failed and the old version cannot come back. Open Plus Manager. It says what to do. |
| The file could not be read as a plugin. | The DLL is damaged. Install the plugin again in Plus Manager. |
| Calls of the version before this one still run. | The version before did something that the hotel has not finished, such as a payment. Start the plugin again in a moment. |
| Calls of the plugin still run. | The plugin was stopped, and minutes later the hotel had still not finished its last calls. The log of the hotel can say what hangs. Start the plugin again. When that does not work, restart the emulator. |
| The id belongs to a marketplace plugin. Only the folder of that plugin can use it. | Take the second folder or DLL with this id out of the plugins folder. |

The emulator runs a copy of the files. It checks the copy before it starts the process, and again right before the process gets it.

A folder that you uploaded yourself cannot hold a special file, such as a pipe, either. Take the file out and run `plugins reload <id>`.

When the start list is missing or broken, a plugin that the list named before stays a marketplace plugin until the emulator stops, also when its marker is gone.

A plugin that you upload yourself has no marker and is not in the list. These rules do not apply to it.

## What happens on each kind of failure

- **A handler throws.** The emulator counts it as a failed handler and writes it to the log. The plugin goes on. For a command, the player gets "Something went wrong with this command."
- **A hook throws or is late.** The hook is skipped, or the action stops when the hook has `CancelOnError`. After three late answers in a row, the emulator skips all hooks of that process until it answers again.
- **A hook class cannot be made at the start.** The log says so, the plugin starts, and the hook fails at each question.
- **A Wired box throws or is late.** An effect does nothing, and a condition is skipped: its stack does not run. See [Wired boxes](wired.md).
- **A handler runs for 30 seconds.** It counts as stuck. The emulator restarts the plugin process and counts it against the plugin.
- **A hook runs for 5 seconds.** The emulator replaces the plugin process.
- **The plugin process ends**, for example on a crash or too much memory. The emulator starts it again, with a growing pause. It keeps the events and sends them after the start.
- **The same plugin ends its process twice in 10 minutes.** The emulator switches it off: `Disabled`.
- **`StartAsync` throws or takes more than 30 seconds.** The plugin is `Failed`.
- **More events wait than the buffer holds (`EventBuffer`).** The plugin did not keep up and is `Failed`.
- **A marketplace plugin fails with events that it did not save.** The events wait for the version that starts next. The owner's `plugins disable` drops them.
- **A save is refused when Plus Manager stops the plugin.** The plugin goes on as before and is not updated. The log and the status name the rows. See [A stop with a confirmed save](rcon-commands.md#a-stop-with-a-confirmed-save).
- **A start of a table fails**, for example when a column changed its type. The plugin is `Failed`, and the detail names the column.

## While a plugin is down

- Its hooks are not asked, also hooks with `CancelOnError`.
- Its Wired boxes are skipped. The furni stay Wired boxes and keep their settings.
- Its furni interactions are plain furni: a use switches the state.
- Its balls keep working with their last numbers.
- Its commands answer "This command is not available right now."
- Events wait and come after the restart.
- After the restart the plugin gets the list of players who are online.

## Find the cause

1. Run `plugins info <id>` and read the state and the detail.
2. Search the log for `Plugin.<id>`.
3. Write a test with the fake hotel that does the same steps. By default the test throws the error of the plugin code. See [Testing with the fake hotel](testing.md).
4. For a debugger, set `"Debug": true` in the `Plugins` part of `Config/config.json`. The emulator then switches the time limits off. Never use it in a live hotel.
