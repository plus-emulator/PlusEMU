# Write a plugin for Plus

A plugin adds features to the Plus emulator without a change to the emulator itself. You write it in C#, build it into one DLL file, and the hotel owner copies that file into the `plugins` folder.

These pages show you how to write, test and load a plugin. Start with [Your first plugin](first-plugin.md). The [quick reference](quick-reference.md) has the most used names on one page.

## What a plugin can do today

- Answer chat commands, such as `:hello`.
- React to events, such as a login or a chat line.
- Stop or change an action before it happens, with a hook: a chat line, a walk, a furni use, place or move, a purchase or a room entry.
- Add Wired effects, conditions and triggers.
- Give furni their own behaviour, make balls with their own numbers, and add furniture rows.
- Read rooms, and place, move and pick up furni, create and copy rooms, for a player.
- Keep settings and texts that the owner can change.
- Store data in its own tables, and keep data per player.
- Give or take credits, other currencies, furni and badges, at most once for each key.
- Read permission keys that the owner gives to ranks.
- Run jobs on a schedule.
- Answer RCON commands, so a website can talk to it.
- Send messages to its client part in Volt, and get messages back.
- Check friendships, and show the friend list of a player in categories.
- Read the pages of the catalogue, and run a text through the word filter.

## Pages

1. [Your first plugin](first-plugin.md): make, build, test and load a plugin.
2. [The manifest](manifest.md): the `plugin.json` file.
3. [How plugin code runs](how-code-runs.md): the queue, hooks and services.
4. [Commands](commands.md): chat commands with typed arguments.
5. [Events](events.md): what the plugin hears from the hotel.
6. [Hooks](hooks.md): stop or change an action of a player.
7. [Wired boxes](wired.md): effects, conditions and triggers in the Wired of a room.
8. [Furniture from plugins](furniture.md): furni interactions, balls and furniture rows.
9. [The rooms API](rooms.md): read and change rooms, and fire triggers from queue code.
10. [Settings and texts](settings-and-texts.md): values that the owner changes.
11. [Storage and player data](storage.md): tables and one row per player.
12. [Giving and taking](rewards.md): currencies, furni and badges with once-only keys.
13. [Permission keys](permission-keys.md): rights that the owner gives to ranks.
14. [Scheduled jobs](scheduled-jobs.md): work that runs again and again.
15. [RCON commands](rcon-commands.md): commands for a website.
16. [Messages to the client part](client-messages.md): talk to the part of the plugin in Volt.
17. [Friends](friends.md): check friendships and show friend categories.
18. [The catalogue](catalog.md): read the pages and their texts.
19. [The word filter](word-filter.md): check a text before others see it.
20. [Testing with the fake hotel](testing.md): unit tests without a server.
21. [When a plugin fails](failures.md): what the owner sees.
22. [Limits](limits.md): time limits, sizes and what a hook may not do.
23. [Updating a plugin](updating.md): a new version without lost data.
24. [Build checks](build-checks.md): the warnings and errors of the SDK while it builds.

## Words used on these pages

- **SDK**: the `Plus.Plugin.Sdk` package. It has every type that a plugin uses.
- **Plugin process**: a second process that the emulator starts. Plugin code runs there, never inside the emulator, so a broken plugin cannot stop the hotel.
- **Owner**: the person who runs the hotel and installs plugins.
- **Fake hotel**: the `Plus.Plugin.Testing` package. It runs your plugin in a unit test, without a server.

## The code on these pages

Every code sample comes from a file that the CI of this repository compiles:

- The sample plugin `docs/plugins/authors/samples/Guide` and its tests in `docs/plugins/authors/samples/Guide.Tests`.
- The template in `templates/plus-plugin`. CI makes a plugin with it and runs that plugin's tests, through `scripts/check-plugin-template.sh`.

A test checks that each sample on these pages is the same as its file. More examples are in `examples/plugins`.
