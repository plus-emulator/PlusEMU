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
- When the plugin is not running, the answer is `busy`. It is also `busy` while the plugin saves its data for a stop. The website can try again in a moment.

## How many callers RCON takes

- RCON answers 64 callers at the same time. The next 128 wait in line, and later ones are refused or get no answer. So wait a moment and try again when a connection fails.
- One connection carries one request. The caller has 2 seconds to send all of it, or the answer is `RCON request timed out.`
- A long command holds up no other caller. Its caller waits for the answer for as long as the command takes.

## The `plugins` command over RCON

The owner's `plugins` command works over RCON too. The answer has the lines that the console shows, in `result`:

```json
{"secret": "...", "command": "plugins", "parameters": ["info", "guide"]}
```

```json
{"status": 0, "message": "ok", "result": ["Guide (guide), version 1.0.0", "State: Active", "..."]}
```

RCON can use every word of the console command: `list`, `info`, `enable`, `disable`, `reload`, `restart` and `forget`. A request with words that the command does not know answers `status` 1 and `invalid_payload`, with the usage in `detail`.

### When a command breaks off

When the emulator has an error during a `plugins` command, the answer has `status` 1, the message `internal_error` and a sentence in `detail`:

```json
{"status": 1, "message": "internal_error", "result": {"id": "fishing", "reason": "...", "reasonCode": "emulator_error"}, "detail": "The command failed in the emulator. The log has the error."}
```

- Only the commands that answer with an object have `result`: `status`, `stop`, `start`, `cancel` and every `purge` command. `id` is empty for `cancel`. The other commands have no `result`.
- The log of the emulator has a line with the error and the name of the command, such as `The command [plugins purge fishing plan] failed`. The log never has the code of a purge.
- The command can have done a part of its work, or all of it. Ask for the status, or send the same command again. A number that the emulator knows is not used twice.

## Operations with a number

Plus Manager installs and updates plugins with four more words, and deletes the data of a plugin with [`plugins purge`](#delete-the-data-of-a-plugin). A plugin does not need them. The server console has them too. The chat command `:plugins` does not. Over RCON they need a secret: without `Rcon:Secret` the answer is `status` 1 and `secret_required`. The secret in `Config/config.json` needs at least 32 characters, or the emulator does not start. [Prepare a hotel for the marketplace](../hotel-setup-for-the-marketplace.md) says how to set it.

| Command | What it does |
|---|---|
| `plugins status <id>` | Changes nothing. |
| `plugins stop <id> <operation>` | Saves everything that the plugin changed, and stops the plugin when the save is confirmed. It stays off until a start, a cancel, or `enable` or `reload` of the owner, also when another plugin is loaded again. After 5 minutes the stop ends by itself. |
| `plugins stop <id> <operation> now` | Ends the process at once and does not call the plugin. Nothing is saved. |
| `plugins start <id> <operation>` | Reads the folder and the start list again and starts the plugin. It also takes back a `disable` of the owner, before the process starts. |
| `plugins start <id> <operation> after <stop>` | The same, but only when the stop with that number still holds. |
| `plugins cancel <operation>` | Ends an operation that waits. After a stop of a plugin that ran, the emulator reads the folder and the start list again and starts the plugin when the list allows it. That is also so after a start that failed. |

How the commands meet each other:

- The emulator takes the commands in the order in which it got them.
- A start that is refused before a process got the files ends no stop. The stop still holds and keeps its result. That is the same for `enable` and `reload`.
- A second stop takes over the first. A start then names the second stop, and the plugin comes back when the stop that holds last is cancelled.
- A start is `done` when the process runs and the plugin is `Active`. A cancel that comes before that ends the process.
- A stop is `done` when the process has ended and the emulator has finished the last calls of the plugin. The process can take 10 seconds (`StopSeconds`) and the calls 20 seconds more. When calls still run after that, the stop is `done` and its reason says so.
- No version starts while calls of the version before it run. A start waits 10 seconds for them. Then it is `failed` and can be tried again.

### A stop with a confirmed save

1. The emulator pauses the plugin. It gets no new events, commands, client messages or RCON commands, and its timers do not fire. New events and changed settings wait for it. Hooks still run: they answer questions that the hotel cannot put off. What a hook changes after the save of step 2 is saved in step 4.
2. The plugin saves every changed row, also rows that an earlier save refused. The database takes all rows and the number of the last event, or nothing.
3. **The save is not confirmed:** the pause ends and the same process goes on. The operation is `failed`, and `refused` names the rows that the database did not take. A second try saves them again.
4. **The save is confirmed:** the plugin gets `StopAsync`. What that code changes is saved in the same way, the process ends and the operation is `done`. Nothing of the plugin runs after that save.
5. **The save after `StopAsync` is refused:** what `StopAsync` changed is lost. The emulator starts the same version again and the operation is `failed`.

Each save has 10 seconds (`StopSeconds`). A cancel before step 4 ends the pause, and the same process goes on.

### Events of the time in between

Events that happen after the stop wait, at most as many as the event buffer holds (`EventBuffer`). They go once, to the first version that is `Active` after the stop: the new one, or the old one when that comes back. A version that fails at its start leaves them for the next one. So does a version that ran, crashed or fell behind, and then failed: the events after its last save go to the version that starts next. When the buffer was full, the reason of the stop says how many events were dropped, also when the stop failed or was cancelled. Commands and client messages do not wait. An emulator that stops loses the events that wait.

### A stop that no version follows

When no version is `Active` 5 minutes after the stop, the stop ends by itself and answers `ended`. The emulator then starts the version from before the stop again, from the copy that it kept. It first waits until the last calls of the plugin are done. When they still run 5 minutes later, the stop ends and the plugin stays off. The start list decides:

| What happened after the stop | The old version comes back when the start list names its files |
|---|---|
| No process got other files | as `files` or as `before` |
| A process got other files | as `files`, or as `before` with `afterRun` true |

In every other case the plugin stays off until somebody starts it. The reason of the stop says what happened. An uploaded plugin starts again with the files in its folder.

The stop stays `done` until the emulator knows how it ends. Then it answers `ended` with its reason, and `result` and `reasonCode` do not change any more. While the old version starts, a cancel of the stop comes too late and changes nothing.

A start with `after` and the number of a stop that has `ended` is refused.

### Check marks

A plugin can be `Active` while its events stand still. So a marketplace plugin gets a check mark every 10 seconds. It is a numbered event that goes through the same line as every other event, but no plugin code runs for it. The next mark comes only after the plugin finished the last one. When `doneEvent` goes up after a start, the plugin takes events and finishes them.

### The answer

The caller makes the number of an operation: 1 to 64 letters, digits and hyphens. Use each number once. A number that the emulator knows changes nothing, whatever command it comes with. The answer then says how that operation is now. The emulator keeps the last 256 finished operations of each plugin, and forgets older ones. It never forgets an operation that runs or a stop that holds.

The answer comes at once, before the work is done. Ask for the status until `result` is no longer `running`. Every answer has the same fields. Over RCON it is an object in `result`, and in the console it is one line:

```json
{"id": "fishing", "boot": "c41d5e0f9a2b7788", "operation": "5d0e", "result": "done", "reason": "", "reasonCode": "", "unfinishedInstall": 0, "state": "Active",
 "version": "1.1.0", "files": "sha256:9f2c...", "messages": 1, "start": 42, "restarts": 0, "ran": true,
 "savedEvent": 18233, "doneEvent": 18251, "refused": [], "refusedCount": 0, "notRegistered": [], "sdk": "1.8"}
```

| Field | What it says |
|---|---|
| `boot` | A new value at every start of the emulator. When it changes, the emulator has forgotten all operations. |
| `operation` | The number of the operation: the one you sent, or the last one of the plugin for `status`. It is empty when there is none. |
| `result` | `running`, `done`, `failed`, `ended` or `cancelled`. `ended` means that it was done and is no longer true, for example a stop after which the plugin started again. |
| `reason` | Why an operation failed or ended, or the detail of the state. A text of the plugin in it, such as an error, has at most 500 characters. |
| `reasonCode` | The fixed word for `reason`, from the [table below](#reason-codes). It is empty when `reason` is empty. |
| `unfinishedInstall` | With `purge_unfinished`: the installation number that needs a new purge. Otherwise 0. |
| `state` | A state from [When a plugin fails](failures.md#the-states), or `Unknown` when the emulator has not seen a plugin with this id. |
| `version`, `files`, `messages` | What the last process of the plugin got. `files` is the hash of those files. Before the first process, `files` is empty and the others come from the plugin folder. |
| `start` | Goes up each time the plugin is started. It stays the same when the emulator restarts the process after a crash. |
| `restarts` | How many times the process ended and was started again. |
| `ran` | True when this operation gave the files of the plugin to a process. It stays as it is when the operation has a result. A version that comes back after a stop does not change it. |
| `savedEvent` | The last event of a save that the database took whole. The emulator reads it from the database when it finds the plugin, so it is also there for a plugin that is off, after a restart, and while the folder is moved away. It is 0 for a plugin without player data. |
| `doneEvent` | The last event that the plugin finished. For a marketplace plugin it also goes up with each check mark. It is 0 until the first process of the plugin runs. |
| `refused` | The rows that kept this stop from a confirmed save, at most 100: `{"table": "visits", "player": 42, "reason": "..."}`. A reason has at most 500 characters. |
| `refusedCount` | How many rows were refused in all. |
| `notRegistered` | What the plugin wanted to add at its start and the emulator refused, such as a command whose name is taken, a message handler, a hook, a Wired box or a furniture row. Each text is the line of the plugin log, for example `The command 'fish' was not added: ...`. There are at most 20 texts of at most 500 characters. The list belongs to the process that runs now, so it is empty when none runs. A refused table is not in it: the plugin then does not start. |
| `sdk` | The SDK version of the emulator. |

A cancel with a number that the emulator does not know answers with an empty `id` and an empty `operation`.

### Reason codes

The text in `reason` is for people and can change. A program reads `reasonCode`. When an operation has no reason of its own, both fields are about the state of the plugin.

| Code | When |
|---|---|
| `stop_unknown` | A `start ... after <stop>` names a stop that the emulator does not know. |
| `stop_ended` | A `start ... after <stop>` names a stop that has ended or was cancelled. |
| `not_a_stop` | A `start ... after <stop>` names a start, or a stop of another plugin. |
| `operation_unknown` | A `cancel` names an operation that the emulator does not know. |
| `calls_still_run` | A start was refused, because calls of the version before this one still run. Try again in a moment. |
| `runs_other_files` | A start was refused, because the plugin runs with other files than the start list names. |
| `plugins_switched_off` | The configuration switches all plugins off. |
| `emulator_stops` | The emulator is shutting down. |
| `emulator_error` | The operation or the command broke off in the emulator. The log has the error. |
| `stopped` | An operation stopped the plugin. |
| `cancelled` | A start was cancelled before the plugin ran. |
| `calls_still_run_after_stop` | A stop is `done`, but calls of the plugin still run. |
| `save_refused` | A stop failed, because the plugin could not save. The same process goes on. |
| `process_ended_in_save` | A stop failed, because the process ended during the save. The emulator starts the plugin again. |
| `stop_code_save_refused` | A stop failed, because the save after `StopAsync` was refused. The same version was started again. |
| `stop_code_save_refused_not_back` | The same, but the version did not start again. |
| `events_dropped` | A stop was cancelled, and events were dropped while it held. |
| `ended_runs` | A stop has ended, because the plugin started again. |
| `ended_old_version_back` | A stop has ended without a new version. The version from before it runs again. |
| `ended_old_version_failed` | The same, but the version from before it did not start. |
| `ended_stays_off` | The same, but the start list does not allow the version from before it. The plugin stays off. |
| `ended_calls_still_run` | The same, but calls of the plugin still run. The plugin stays off. |
| `ended_was_off` | A stop has ended, and the plugin was off before it. |
| `ended_taken_over` | A stop has ended, because a later stop took over. |
| `ended_not_running` | A start that was `done` has ended. The plugin does not run any more. |
| `new_version_ran` | The old version may not come back, because the new version ran. |
| `list_missing` | The start list does not exist. |
| `list_broken` | The start list cannot be read, or its form is wrong. |
| `list_not_named` | The start list does not name the plugin. |
| `list_off` | The start list says that the plugin is off. |
| `list_blocked` | The start list blocks the plugin. |
| `list_refused` | The start list changed while the plugin started. Start it again. |
| `other_marker` | The `.managed` marker of the plugin folder is missing, is broken or does not agree with the start list or with the uninstall that asks. |
| `other_files` | The plugin files are not the files that the start list names. |
| `special_file` | The plugin folder holds a pipe, a socket or a device. |
| `holds_link` | The plugin folder holds a link. |
| `invalid_file_name` | The name of a file in the plugin folder is not valid text. |
| `not_in_folder` | There is no plugin with this id in the plugins folder. |
| `no_plugin_file` | The plugin folder has no DLL with the name of the folder. |
| `unreadable_file` | The DLL cannot be read as a plugin. |
| `invalid_manifest` | A value in `plugin.json` is missing or not valid. |
| `reserved_id` | The id is a word that the hotel or the registry uses itself. See [the id](manifest.md#the-id). |
| `needs_newer_sdk` | The plugin needs a newer SDK than the emulator has. |
| `id_taken` | Another plugin has the id. |
| `other_id` | The plugin file has another id than before. |
| `files_not_copied` | The emulator could not copy the plugin files. |
| `switched_off_by_owner` | The owner switched the plugin off with `disable`. |
| `plugin_error` | The error came from the plugin itself. |
| `start_timeout` | The plugin did not start in time. |
| `fell_behind` | Too many events waited for the plugin. |
| `plugin_stuck` | Code of the plugin hung. |
| `memory_limit` | The process used too much memory. |
| `process_not_started` | The process could not be started. |
| `process_no_answer` | The process did not answer. |
| `process_ended` | The process ended. |
| `process_stopped` | The emulator ended the process. |
| `other_protocol` | The process speaks another version of the protocol. |
| `protocol_broken` | The process sent something that the emulator could not read. |
| `switched_off_after_crashes` | Plus switched the plugin off, because its process ended again and again. |
| `in_use` | A purge keeps something, because the hotel still uses it. `uses` says what. |
| `no_record` | A purge keeps a furniture row or a permission key, because no record says that the plugin made it. |
| `record_other_installation` | A purge keeps something that another installation of the plugin made. |
| `changed_since` | A purge keeps a furniture row or a catalogue entry whose name was changed after the plugin made it. |
| `wildcard_right` | A purge keeps a right with a wildcard, such as `fishing.*`. |
| `hotel_keys` | A purge keeps every permission key and limit, because the id of the plugin is a word that the hotel uses itself. |
| `other_folder` | A purge keeps the plugin folder, because its marker names another installation. |
| `no_rule` | A purge keeps something on record that this emulator cannot remove. |
| `could_not_remove` | A purge keeps something, because the emulator tried to remove it 5 times and could not. The purge then ends with `failed` and this code. |
| `purge_unavailable` | This hotel has no database for a purge. |
| `not_switched_off` | A plan or a run was refused, because the start list does not say that the plugin is off or blocked. |
| `plugin_runs` | A plan or a run was refused, because the plugin runs or starts. |
| `list_other_installation` | A plan or a run was refused, because the start list has another installation number. |
| `purge_runs` | A start or a plan was refused, because a purge deletes the data of the plugin now. |
| `purge_unfinished` | A start or a plan was refused, because a purge could not remove everything. `unfinishedInstall` is the installation that needs a new plan first. |
| `purge_unknown` | The emulator knows no plan with this removal number. |
| `purge_cancelled` | The uninstall with this number was cancelled. Its plan can never run. |
| `purge_replaced` | A plan was cancelled, because a later uninstall of the same plugin has a plan. |
| `purge_over` | A run was refused, because the plan is not waiting for a code any more. |
| `purge_begun` | A cancel came too late. The deletes have started, and the purge runs to its end. |
| `code_wrong` | A run was refused, because the code is not the code of this plan. |
| `code_old` | A run was refused, because the code is older than 5 minutes. Make the plan again. |
| `plan_outdated` | A run was refused, because the plugin has more data than the plan names. Make the plan again. |
| `purges_unread` | A start was refused, because the emulator could not read whether a purge runs. It tries again at the next start. |
| `purge_step_failed` | A step of a purge that runs failed. The emulator tries it again, up to 5 times. With `failed`: the purge could not begin. |
| `not_forgotten` | A purge is `done`, but the running emulator still has something of the plugin in memory. Start the emulator again before you install the plugin again. |
| `rows_added` | A purge keeps a table, because it has more rows than the plan names. |

## Delete the data of a plugin

`plugins purge` deletes what a marketplace plugin left behind. [Uninstalling a plugin](uninstalling.md) says what goes and what stays. It is on the console and, with a secret, over RCON. An `estimate`, a `plan` and a `run` count the rows of the plugin first, so with very large tables the answer can take minutes. The chat command does not have it.

| Command | What it does |
|---|---|
| `plugins purge <id> estimate [page]` | Counts what would go and what would stay. It changes nothing and works while the plugin runs. |
| `plugins purge <id> plan <install> <removal>` | Writes down the plan and answers with the code that starts it. It deletes nothing. |
| `plugins purge <id> run <removal> <code>` | Starts the plan. It answers at once. |
| `plugins purge <id> cancel <removal>` | Ends a plan whose deletes have not started. A plan with this number can never run any more, also when it is made later. |
| `plugins purge <id> status <removal> [page]` | Changes nothing. Says how far the purge is, also after the emulator started again. |

`<install>` is the installation number from the start list. `<removal>` is the number of the uninstall. The caller makes it, with the letters of an operation number: 1 to 64 letters, digits and hyphens. `<page>` is a number from 1 up. Other words answer with the usage.

**A plan and a run need a plugin that is off.** The start list has to name the plugin with the state `off` or `blocked` and with the same installation number. The `.managed` marker in the plugin folder has to agree, when there is one. No process and no call of the plugin may run.

**The code** has 32 characters and holds for 5 minutes. It fits one plan of one uninstall and is only in the answer to `plan`. The emulator keeps a hash of it and writes the code to no log. The server console shows it on the screen only. A `plan` with the same number makes a new plan with a new code, for as long as nothing runs. A plan with another number cancels the older plan of the plugin.

**The run:**

1. The emulator counts again. When the plugin has more than the plan names, the answer is `refused` with `plan_outdated`.
2. It gives the folders of the plugin another name, which starts with `.purge-`. Only these folders are deleted. A folder that comes under the old name later is left alone.
3. It deletes one thing after the other and writes down each one in the database: catalogue entries, furniture rows, settings and texts, permission keys, once-only keys, tables, folders, Wired boxes, interactions and balls, and the saved event number.
4. Right before each delete it checks again that nothing points at the row. What is in use by then stays. So a purge can delete less than the plan names, and never more.
5. A step that fails is tried again after 1, 2, 4 and 8 seconds. `reasonCode` is then `purge_step_failed`. After 5 tries the purge goes on without it. What could not be removed stays with the code `could_not_remove`, and the purge ends with `failed`. The plugin stays off until a new plan, with a new removal number, took the rest. While the database is away the purge waits for it, and that does not count as a try.

From the moment the deletes start the purge runs to its end, also when the emulator stops in between: the next start goes on with the same plan and needs no new code. Until then every start of the plugin is refused, also `enable`, `reload` and the start of a new installation. The purge leaves the entry in the start list. Plus Manager removes it.

### The answer of a purge

Every answer has the same fields. Over RCON it is an object in `result`:

```json
{"id": "fishing", "boot": "c41d5e0f9a2b7788", "install": 3, "removal": "7f31", "result": "planned", "reason": "", "reasonCode": "", "unfinishedInstall": 0,
 "step": "", "begun": false, "code": "0f3c...", "codeSeconds": 300,
 "totals": {"tables": 2, "rows": 1311, "players": 1204, "playersUnknown": false, "settings": 3, "texts": 5, "keys": 2, "rankRights": 2, "playerRights": 0, "rankLimits": 1,
  "onceKeys": 87, "furniture": 1, "catalog": 0, "wiredBoxes": 1, "interactions": 1, "balls": 0, "folders": 3,
  "keptFurniture": 1, "keptKeys": 0, "keptOther": 0, "furni": 214},
 "page": 1, "pages": 1,
 "items": [
  {"kind": "furniture", "name": "fishing_rod", "count": 1, "action": "keep", "reason": "Still in use: 214 player furni.", "reasonCode": "in_use",
   "uses": [{"what": "player_furni", "count": 214}], "done": true, "removed": 0},
  {"kind": "table", "name": "plg_fishing_catches", "count": 1204, "action": "remove", "reason": "", "reasonCode": "", "uses": [], "done": false, "removed": 0}
 ]}
```

| Field | What it says |
|---|---|
| `boot` | A new value at every start of the emulator. A purge is still known after a start. |
| `install`, `removal` | The installation number and the number of the uninstall. An estimate has the number from the start list, or 0, and an empty `removal`. |
| `result` | See the table below. |
| `reason`, `reasonCode` | Why a command was refused or a purge ended, with the code from the [table above](#reason-codes). |
| `step` | The kind of the item that is next, while the purge runs. |
| `begun` | True from the moment the deletes start. From then on the purge cannot be cancelled. |
| `code`, `codeSeconds` | The code and how long it holds. Empty and 0 in every answer except the one to `plan`. |
| `totals` | The numbers of the plan. They stay as they are while the purge runs. |
| `page`, `pages`, `items` | The items of this page. A page has at most 100 items and 32 KB. The order stays the same. A page above `pages` has no items. |

| `result` | When |
|---|---|
| `estimate` | The answer to `estimate`. |
| `planned` | The plan waits for its code. |
| `running` | The purge runs. |
| `done` | The purge is at its end, and the id is free. The items with the action `keep` stayed, because the hotel uses them or they are not of the plugin. |
| `cancelled` | The plan was cancelled and can never run. |
| `failed` | When `begun` is false: nothing is gone, and the plan can be made again with the same number. When `begun` is true: a part is gone, and a new plan with a new number takes the rest. |
| `refused` | The command changed nothing. `reason` says why. |
| `unknown` | The emulator has no plan with this number. |

A `plan` or `run` with the number of a purge that runs, is done or was cancelled answers with that purge. A `cancel` that comes too late does the same, with the code `purge_begun`.

| In `totals` | What it counts |
|---|---|
| `tables`, `rows`, `players` | The tables that go, their rows, and the players who have a row in one of them. |
| `playersUnknown` | True when the count of the players took too long. `players` is 0 then, and there can be many. |
| `settings`, `texts`, `onceKeys` | What goes of each. |
| `keys`, `rankRights`, `playerRights`, `rankLimits` | The permission keys that go, and what ranks and single players hold of them. |
| `furniture`, `catalog`, `wiredBoxes`, `interactions`, `balls`, `folders` | What goes of each. |
| `keptFurniture`, `keptKeys`, `keptOther` | What stays. |
| `furni` | The furni in the hotel that stay and lose the behaviour of the plugin. |

| In an item | What it says |
|---|---|
| `kind` | `catalog_offer`, `catalog_page`, `furniture`, `setting`, `text`, `permission_key`, `once_keys`, `table`, `folder`, `resource`, `wired_box`, `interaction`, `ball` or `saved_event`. |
| `name` | The name of the thing. A folder is `files`, `copies` or `data`. Once-only keys and the saved event have the plugin id. |
| `count` | The rows of a table, the number of once-only keys, or 1. |
| `action`, `reason`, `reasonCode` | `remove` or `keep`, and why it is kept. An item can change from `remove` to `keep` during the purge. |
| `uses` | What points at it or needs it: `{"what": "player_furni", "count": 214}`. |
| `done`, `removed` | Whether the purge is done with it, and how much of `count` it removed. |

The words in `uses`:

- For a furniture row: `player_furni`, `gifts`, `catalog_offers`, `marketplace_offers`, `crafting_altars`, `crafting_recipes`, `crafting_ingredients`, `recycler_prizes`, `mystery_box_prizes`, `music_discs`, `campaign_rewards`, `hotel_settings`, `talent_gifts`, `reward_track_prizes`, `daily_task_rewards`, `mintable_items`, `pet_packages`, `quests`, `collectibles`, `catalog_promotions`, `wired_contracts`, `wired_rewards`, or the name of another table with a foreign key to the row.
- For a permission key: `catalog_pages`, `navigator_categories`, `room_models`, `chat_styles` and `badges` need it. `ranks`, `players` and `limits` hold it.
- For a catalogue page: `catalog_offers` and `catalog_pages`.
- For a catalogue offer: `catalog_pages` of others than the plugin, `targeted_offers`, `club_gifts`, `limited_offers`, `catalog_promotions`, or the name of another table with a foreign key to the offer.
- For a table: `tables` with a foreign key to it.
- For a Wired box, an interaction or a ball: `player_furni`. It goes all the same, and the furni stay.

## A plugin that pauses

An RCON command of a plugin that pauses for a stop is not an operation. It answers with `status` 1 and the message `busy`.

## Rules

- The name starts with the plugin id and a dot, such as `guide.points`. After that come lower-case letters, digits, `_` and `.`. The whole name has at most 64 characters. A name that breaks the rule is not added, and the plugin log says why.
- A command of the hotel with the same name always wins.
- The website sends at most 8 parameters. A parameter has no colon and no line break.
- The command runs on the plugin's queue. It has 5 seconds, and its text has at most 32,000 characters.

## Test an RCON command

`hotel.RconAsync(name, parameters)` runs the command. See the test in [Scheduled jobs](scheduled-jobs.md).
