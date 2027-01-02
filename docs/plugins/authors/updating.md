# Updating a plugin

The owner can replace a plugin while the hotel runs. The players and the data of the plugin stay.

## Steps for the owner

1. Build the new version. Raise `version` in `plugin.json`, for example from `1.0.0` to `1.1.0`.
2. Copy the new DLL over the old one in the `plugins` folder. This works while the plugin runs, because the emulator runs a copy of the file.
3. Type `plugins reload <id>` in the server console, for example `plugins reload guide`.
4. Check with `plugins list` that the new version is `Active`.

Plus Manager updates a plugin that it installed from the marketplace. Do not copy files into the folder of such a plugin: the emulator does not start files that Plus Manager did not check.

What happens during the reload:

- The plugin gets `StopAsync`, and then the SDK saves its player data.
- The emulator restarts the plugin process with the new file. Other plugins in the same process restart with it.
- Events that happen meanwhile wait and come after the start.
- After the start the plugin gets the players who are online, with their player data.

## An update by Plus Manager

Plus Manager stops the old version, puts the new files in place and starts the new version. What your plugin should know:

- **The old version stops only after a confirmed save.** The emulator pauses the plugin: no new events, commands or messages and no timers. Hooks still run. Then all changed `[PlayerData]` rows are saved, or none. One row that does not fit stops the update, and the old version goes on. So keep every value inside its column.
- **`StopAsync` runs after that save.** What it changes in `[PlayerData]` rows is saved too. When that save fails, the change is lost and the old version starts again. Do not leave important work for `StopAsync`.
- **Events of the time in between go to the new version**, once and in order. After a step back they go to the old version. Commands and client messages of that time are not kept.
- **The new version can be taken back.** It is watched for 2 minutes. When it does not work, the old version runs again on the tables as the new version left them. Say with `backTo` in the package from which version on that works.

## What may change from one version to the next

| Change | Result |
|---|---|
| A new table, a new column or a new index | The emulator adds it at the start. A new column starts with zero or an empty text. |
| A column that is gone from the class | The column stays in the database. The plugin does not see it. |
| A column with another type, another `[MaxLength]`, or another key | The plugin does not start. The detail names the column. Use a new column or a new table instead. |
| A new setting or text | The emulator stores it with its default. |
| A setting or text with a new default | The value that is stored stays. The new default counts only in a new hotel. |
| A renamed property of a settings class | It is a new setting, with the default. The old value stays in the table. |
| A new command, hook, handler or job | It works after the reload. |
| New fields of a Wired box | A box in a loaded room keeps its old fields until the room loads again. A stored value that no longer fits takes the default of the field. |
| A Wired box of another kind with the same name | The box is not added. A box keeps its kind. |
| A Wired box that is gone | Its furni stay boxes and are skipped, until the owner runs `plugins forget <id>` after the plugin is gone. |
| A furni interaction or a ball that is gone | Its furni are plain furni. A ball keeps its last numbers until `plugins forget <id>`. |
| A changed `[FurniDefinition]` | The row in the table `furniture` stays as it is. The emulator adds a row only for an item name that is new. |
| A new permission key | The emulator adds it at the start. The owner gives it to ranks. |
| A message that an older client part cannot read | Raise `messages` in `plugin.json` and in the client part. |
| A new id | It is a new plugin, with no data. Do not change the id. |

## The SDK version

`sdk` in `plugin.json` is the SDK version that the plugin was built for. The emulator always brings its own SDK, so a plugin built for an older SDK runs on a newer emulator. A plugin that needs a newer SDK than the emulator has is `Rejected`, and the owner must update the emulator first.

| SDK | What is new |
|---|---|
| `1.8` | `IPlayerActions.DeleteFurniAsync` deletes furni from the inventory of a player, all or none. In the fake hotel, `FakePlayer.AddInventoryFurni` puts furni with an id in the inventory and `FakePlayer.IsTrading` makes the player trade. A plugin that uses them needs `"sdk": "1.8"`. |
| `1.7` | `IPlayer.IsFriendAsync` checks a friendship, and `IPlayer.ShowFriendCategoriesAsync` shows the friend list of a player in categories. The fake hotel has `FakePlayer.Befriend`, `Friends` and `ShownFriendCategories`. A plugin that uses them needs `"sdk": "1.7"`. See [Friends](friends.md). |
| `1.6` | `WiredEventKinds.SkipsCamera` (`skips_camera`) names the event of a player who skips the camera control of Wired. A plugin that uses it needs `"sdk": "1.6"`. |
| `1.5` | `WiredEventKinds.UiInput` (`ui_input`) and `WiredEventKinds.UiClosed` (`ui_closed`) name the Wired UI events: a player used a Wired UI window, or closed it. A plugin that uses them needs `"sdk": "1.5"`. |
| `1.4` | `IRooms` adds, removes and orders temporary avatars: `AddTemporaryAvatarsAsync`, `RemoveTemporaryAvatarsAsync` and `OrderTemporaryAvatarsAsync`. `FakeRoom.TemporaryAvatars` shows them in the fake hotel. A plugin that uses them needs `"sdk": "1.4"`. |
| `1.3` | `IPlayerActions.ShowEffectAsync` shows an effect on the avatar in its room, and `FakePlayer.ShownEffect` shows it in the fake hotel. `GiveCurrencyAsync` and `TakeCurrencyAsync` take every currency of the hotel, such as a seasonal currency. A plugin that uses them needs `"sdk": "1.3"`. |
| `1.2` | `IPlayer.CommandsAsync()` lists the chat commands that a player may use, and the fake hotel has `AddHotelCommand`. A plugin that uses them needs `"sdk": "1.2"`. |
| `1.1` | `FurniToMove` has `State` and `Height`, so `MoveAsync` can set the state and the height of a furni. A plugin that uses them needs `"sdk": "1.1"`. |
| `1.0` | The first SDK. |

## Test the update

Write a test with the fake hotel that adds rows with `hotel.Storage` as the old version left them, and then checks that the new version reads them.
