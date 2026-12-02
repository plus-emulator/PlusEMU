# Example plugins

Nine small plugins written against the plugin SDK in `Plus.Plugin.Sdk`. Each one shows a part of the SDK in real code. All of them build. `Levels` runs in the emulator today. The others use parts of the SDK that the emulator does not have yet, and the list below says which.

| Plugin | Id | What it shows | Still missing in the emulator |
|---|---|---|---|
| `Levels` | `levels` | Player data, event handlers, commands, settings, texts, a scheduled job, a top list from storage and a reward with a once-only key. | Nothing. |
| `WalkLimit` | `walklimit` | A hook that stops walk requests that come too fast, with a permission key that skips the limit. | Nothing. |
| `Wardrobe` | `wardrobe` | A plugin table with a key of two columns, commands, and a permission key that carries a number per rank. | Nothing. |
| `RoomCopy` | `roomcopy` | A staff command with typed arguments that copies a room with `IRooms`. | Rooms (`IRooms`). |
| `StackCopy` | `stackcopy` | Hooks that share state with a command and hand work to the plugin's queue, a room snapshot, an inventory count and a batch call that places furni. | Room snapshots and furni calls. |
| `CustomBall` | `customball` | A ball furni with its own numbers through `[FurniBall]`, read from settings, and its furniture row through `[FurniDefinition]`. | Furniture from plugins. |
| `CollisionWired` | `collision` | A Wired trigger that the plugin fires, a condition and an effect, each with a described editor form and a furniture row. | Rooms (`IRooms`) for the room snapshot and firing the trigger from the queue, and furniture rows from plugins. |
| `TeamWired` | `teamwired` | Wired effects and a condition that work with game teams, with a team field in the editor form. | Furniture rows from plugins (`[FurniDefinition]`). The owner adds the furni rows by hand until then. |
| `BattlePass` | `battlepass` | Tables, player data, messages to and from the client part, a request with a typed answer, rewards with once-only keys and a schedule. | Messages to the client part, purchase and furni events. |

A part of the SDK that the emulator does not have yet throws `NotSupportedException` with a clear text when a plugin uses it.

## Build

You need the .NET SDK 11.0.100 or a later patch. From the repository root:

```sh
dotnet build examples/plugins/Plugins.slnx
```

To build one plugin, build its project, for example `dotnet build examples/plugins/Levels`.

## Install

The build writes the plugin to `bin/Debug/net11.0/<id>.dll` in the plugin's folder, for example `examples/plugins/Levels/bin/Debug/net11.0/levels.dll`. Copy that DLL to the `plugins` folder of the emulator. The DLL holds its `plugin.json`, so you copy only the one file.

## Start a plugin of your own

The quickest start is the `plus-plugin` template. [Your first plugin](../../docs/plugins/authors/first-plugin.md) shows the steps.

You can also copy one example folder and change three things:

1. `plugin.json`: a new `id`, `name` and `version`.
2. The project file: `AssemblyName` is the new id.
3. The names of Wired boxes, furni interactions, furniture rows, messages and permission keys: they start with the new id.

The project references the SDK project and imports `Plus.Plugin.Sdk/build/Plus.Plugin.Sdk.targets`. The import embeds `plugin.json` in the DLL, and the build fails when the file is missing.
