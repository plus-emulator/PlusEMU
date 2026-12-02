# Write a plugin for Plus

A plugin adds features to the Plus emulator without a change to the emulator itself. You write it in C#, build it into one DLL file, and the hotel owner copies that file into the `plugins` folder.

These pages show you how to write, test and load a plugin. Start with [Your first plugin](first-plugin.md). It takes about 15 minutes.

## What a plugin can do today

- Answer chat commands, such as `:hello`.
- React to events, such as a login or a chat line.
- Stop or change an action before it happens, with a hook. Today a hook can see chat lines and walk requests.
- Keep settings and texts that the owner can change.
- Store data in its own tables, and keep data per player.
- Give or take credits, other currencies, furni and badges, at most once for each key.
- Read permission keys that the owner gives to ranks.
- Run jobs on a schedule.
- Answer RCON commands, so a website can talk to it.
- Send messages to its client part in Volt, and get messages back.

Rooms, Wired boxes and furniture interactions are not ready yet. The SDK has their types, but the emulator does not use them. These pages leave them out.

## Pages

1. [Your first plugin](first-plugin.md): make, build, test and load a plugin.
2. [The manifest](manifest.md): the `plugin.json` file.
3. [How plugin code runs](how-code-runs.md): the queue, hooks and services.
4. [Commands](commands.md): chat commands with typed arguments.
5. [Events](events.md): what the plugin hears from the hotel.
6. [Hooks](hooks.md): stop or change a chat line or a walk.
7. [Settings and texts](settings-and-texts.md): values that the owner changes.
8. [Storage and player data](storage.md): tables and one row per player.
9. [Giving and taking](rewards.md): currencies, furni and badges with once-only keys.
10. [Permission keys](permission-keys.md): rights that the owner gives to ranks.
11. [Scheduled jobs](scheduled-jobs.md): work that runs again and again.
12. [RCON commands](rcon-commands.md): commands for a website.
13. [Messages to the client part](client-messages.md): talk to the part of the plugin in Volt.
14. [Testing with the fake hotel](testing.md): unit tests without a server.
15. [When a plugin fails](failures.md): what the owner sees.
16. [Limits](limits.md): time limits, sizes and what a hook may not do.
17. [Updating a plugin](updating.md): a new version without lost data.

## Words used on these pages

- **SDK**: the `Plus.Plugin.Sdk` package. It has every type that a plugin uses.
- **Plugin process**: a second process that the emulator starts. Plugin code runs there, never inside the emulator, so a broken plugin cannot stop the hotel.
- **Owner**: the person who runs the hotel and installs plugins.
- **Fake hotel**: the `Plus.Plugin.Testing` package. It runs your plugin in a unit test, without a server.

## The code on these pages

Every code sample comes from a file that the build of this repository compiles:

- The sample plugin `docs/plugins/authors/samples/Guide` and its tests in `docs/plugins/authors/samples/Guide.Tests`.
- The template in `templates/plus-plugin`.

A test checks that each sample on these pages is the same as its file. More examples are in `examples/plugins`.
