# Testing with the fake hotel

The fake hotel runs your plugin in a normal unit test, without a server and without a plugin process. It is the `Plus.Plugin.Testing` package. The template adds it to the test project for you.

## A first test

<!-- sample: docs/plugins/authors/samples/Guide.Tests/GuideTests.cs#first -->
```csharp
using Plus.Plugin;
using Plus.Plugin.Testing;
using Xunit;

namespace Guide.Tests;

public sealed class WelcomeTests
{
    [Fact]
    public async Task APlayerWhoLogsInIsWelcomed()
    {
        await using var hotel = await FakeHotel.StartAsync<GuidePlugin>();

        var frank = await hotel.LoginAsync("Frank");

        Assert.Equal("Welcome, Frank. Players online: 1.", frank.Bubbles[0].Text);
    }
}
```

`FakeHotel.StartAsync<TPlugin>()` loads every class of the plugin's DLL, the way the emulator does. It reads `plugin.json` from the DLL, makes the services, and runs `StartAsync`. `await using` stops the plugin at the end of the test.

## Make things happen

Each step of a test returns after the plugin has handled it, so the next line can check the result.

| Step | What happens |
|---|---|
| `AddPlayer(name)` | A player who exists and is offline. |
| `LoginAsync(name)` or `LoginAsync(player)` | The player logs in. Player data is loaded, then the plugin gets `PlayerLoggedIn`. |
| `LogoutAsync(player)` | The player leaves the room, logs out, and the player data is saved. |
| `EnterRoomAsync(player, room)`, `LeaveRoomAsync(player)` | The player enters or leaves a room. The room entry hooks are asked first. |
| `SayAsync(player, text)` | The player says a line in the room. A line like `:hello` runs a command, when the player may use it. Any other line goes to the chat hooks and then to `PlayerChatted`. Everyone in the room hears it. |
| `SayAsync(player, text, kind, heardBy)` | The same, but only the players in the list hear the line. See [Who hears a line](#who-hears-a-line). |
| `WhisperAsync(player, target, text)` | The player whispers to another player in the room. The line goes to the chat hooks and then to `PlayerChatted` with its `Target`. A whisper runs no command. |
| `LoadCatalog(pages)` | The hotel loads the catalogue with these pages and a new revision. See [The catalogue](catalog.md#test-it). |
| `WalkAsync(player, tile)` | The player clicks a tile. The walk hooks are asked first. |
| `UseFurniAsync(player, furni)`, `PlaceFurniAsync(player, definition, tile, rotation)`, `MoveFurniAsync(player, furni, tile, rotation)` | The player uses, places, or moves and turns a furni. The furni hooks are asked first, then the plugin gets the furni event. A placed furni gets a new id. |
| `PurchaseAsync(player, page, offer, name, amount, credits)` | The player buys an offer. The purchase hooks are asked first, then the plugin gets `PurchaseCompleted`. |
| `PublishAsync(event)` | Any other event, such as `AchievementUnlocked` or `FurniPlaced`. |
| `ClientReadyAsync(player)` | The client part is ready. The plugin gets `ClientPartReady`. |
| `SendFromClientAsync(player, message)`, `RequestFromClientAsync(player, request)` | The client part sends a message or a request. `RequestFromClientAsync` returns the typed answer, and throws when no handler answered. |
| `RconAsync(name, parameters)` | A website runs an RCON command. |
| `ChangeSettingAsync(name, value)`, `ChangeText(name, value)` | The owner changes a setting or a text. |
| `AdvanceAsync(time)` | Fake time passes. Jobs run, player data is saved every 5 seconds, and `TimeProvider` moves. |
| `UseInteractionAsync(use)`, `WalkOnInteractionAsync(step)`, `WalkOffInteractionAsync(step)`, `PlaceInteractionAsync(placement)`, `MoveInteractionAsync(move)` | A step of a furni interaction runs. The result is the list of its actions, or null when the emulator would not ask the plugin. |
| `StopAsync()` | The plugin stops and saves its player data. |

## Who hears a line

`PlayerChatted.HeardBy` has the players who heard a line:

- `SayAsync(player, text)` and `SayAsync(player, text, ChatKind.Shout)`: every player in the room of the speaker.
- `WhisperAsync(player, target, text)`: the sender and the target.
- `SayAsync(player, text, ChatKind.Whisper)`: only the sender.
- `SayAsync(player, text, kind, heardBy)`: the players in the list, and always the speaker. A player who is in the list twice counts once.

Use the list to test that a plugin shows nothing to a player who could not hear the line. For example, after `hotel.SayAsync(frank, "roll", ChatKind.Talk, [bob])` a third player in the room gets nothing.

The step throws an `ArgumentException` when a player in the list is not in the room of the speaker, and for `ChatKind.Whisper`. Use `WhisperAsync` for a whisper.

## Check what the plugin did

| Where | What you find |
|---|---|
| `player.Whispers`, `player.Alerts`, `player.Bubbles` | What the player got to read. A whisper needs a room: the fake drops one to a player in no room, as the emulator does. |
| `player.Messages` | What reached the client part, after the trip through JSON. |
| `player.Wallet`, `player.Badges`, `player.Furni` | What the player has. A test can fill them first. |
| `player.AddInventoryFurni(definition, amount)`, `player.InventoryFurni`, `player.IsTrading` | Furni with an id in the inventory, which `DeleteFurniAsync` can delete, and whether the player trades. |
| `player.Effects`, `player.Sanctions`, `player.Look`, `player.Motto` | What the plugin changed. |
| `player.Friends`, `player.ShownFriendCategories` | The friends of the player, which `player.Befriend(other)` sets on both sides, and the friend categories that a plugin showed. See [Friends](friends.md). |
| `player.ShownEffect` | The effect that the avatar shows in its room. 0 is none. It goes back to 0 when the player leaves the room. |
| The result of `SayAsync` | `Shown`, `Stopped` or `Command`, the text the room saw, and the reason of a hook. |
| The `HookResult` of the other hook steps | `Allowed`, and the reason when a hook stopped the action. |
| `hotel.Storage` | The plugin's tables. |
| `hotel.Log` | The lines of the plugin log. |
| `hotel.Failures` | Plugin code that threw. |
| `hotel.Services` | The plugin's container, to take a handler or a service. |
| `hotel.Rooms` | The fake rooms and furniture definitions. A test fills them, and reads `Fired`, `Sent` and the `TemporaryAvatars` of each room. See [The rooms API](rooms.md). |
| `hotel.Balls`, `hotel.FurnitureRows` | The numbers of the balls and the furniture rows that the emulator would accept. See [Furniture from plugins](furniture.md). |
| `hotel.NewActions()` | A `RoomActions` for a Wired effect that the test runs itself. |

## Set up a test

`StartAsync` takes options:

- `options.Settings["name"]` and `options.Texts["name"]`: values of the owner, by the name in snake case.
- `options.ThrowFailures`: by default, the step throws the error of plugin code that failed, so your test shows it. Set it to `false` to test what the emulator does instead: it writes the failure down and goes on.
- `options.Classes`: only these classes of the plugin take part. Use it to test one class alone.
- `options.PluginId`: an id when the classes are not in a plugin DLL with a `plugin.json`.
- `options.StartsAt`: the time that `TimeProvider` gives the plugin at the start. The default is 7 December 2026, 12:00 UTC.

The word filter has no words at the start. `hotel.AddFilteredWord(word, replacement)`, `hotel.AddBannedWord(word, replacement)` and `FilteredWords` of a fake room add them for `IWordFilter`. `player.HideWords(words)` sets the words that one player hides. See [The word filter](word-filter.md#test-it).

A player gets keys with `player.Grant(key)` and numbers with `player.SetNumber(key, number)`.

The fake hotel has no chat commands of its own. `hotel.AddHotelCommand(name, usage, description, permission)` adds one, so `player.CommandsAsync()` lists it together with the commands of the plugin. An empty permission key lets every player use it. Saying it in chat does not run it.

## The same rules as the emulator

The fake hotel follows the rules of the emulator for what it copies: the checks of the manifest, the names of commands and RCON commands, typed command arguments, the order of hooks, `CancelOnError`, the text of a chat hook, the reason of a stopped action as a whisper or an alert, hook classes made at the start, calls from a hook, keys that were not declared, the rules for tables and columns, storage queries, transactions, player data and when it is saved, once-only keys, the checks of gifts, kicks and player changes, the 250 ms jobs, settings parsing, messages through JSON, the text limits of whispers, alerts and hook reasons, the size limit of messages to a client part, the names and checks of furni interactions, balls, Wired boxes and furniture rows, the actions that the emulator drops, and the batch rules and texts of the rooms API.

It does not copy time limits, rate limits, budgets or restarts, and it does not run a chat line through the word filter. It does not know which badges, furni and room models the hotel has. It is not a room engine: `hotel.Rooms` keeps simple lists that the test fills, and a hook step that names a furni takes the `FurniInfo` that the test gives. Balls do not move.

Whispers, the word filter and the catalogue also differ from the emulator:

- `SayAsync(player, text, ChatKind.Whisper)` gives a whisper without a `Target`. Use `WhisperAsync` for a whisper with one.
- `WhisperAsync` throws an `InvalidOperationException` when the target is not in the room of the player. In the emulator the plugin gets no event for such a whisper.
- No fake player ignores another player or has whispers switched off. To test a whisper that the target did not see, use `SayAsync` with `ChatKind.Whisper`.
- The fake hotel has no tents, no chat distance and no Wired boxes that hide a line. Name the players who hear a line instead. The speaker always hears it. In the emulator a Wired box can hide a line from the speaker too.
- A room can have any number of `FilteredWords`. In the emulator a room has at most 100.
- A word of the hotel filter is always replaced inside longer words too. The emulator can also have words that it replaces only as a whole word.
- The 1 MB limits of a catalogue page and of a filter answer are not checked.

The fake hotel does not run Wired. It puts the Wired box classes in the plugin's container, so a test can call `Run` or `Check` itself. See [Wired boxes](wired.md).

## Run the tests

```sh
dotnet test
```
