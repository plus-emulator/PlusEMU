# The word filter

`IWordFilter` runs a text through the word filter of the hotel. Use it before the plugin shows a text of a player to other players. Ask for it in a constructor. It needs SDK 1.9, so the plugin needs `"sdk": "1.9"` in `plugin.json`.

<!-- sample: docs/plugins/authors/samples/Guide/WordFilter.cs#check -->
```csharp
public sealed record TellRoomArguments([Rest] string Text);

[Command("tellroom", Description = "Shows a text to everyone in the room")]
public sealed class TellRoomCommand(IWordFilter filter, IPlayers players) : ICommand<TellRoomArguments>
{
    public async ValueTask ExecuteAsync(CommandContext context, TellRoomArguments arguments)
    {
        var room = context.Player.RoomId;
        var result = await filter.CheckAsync(arguments.Text, room);

        if (result.HasBannedWord) {
            context.Reply("This text has a word that is not allowed.");

            return;
        }

        foreach (var player in players.Online.Where(player => player.RoomId == room)) {
            await player.BubbleAsync($"{context.Player.Name}: {result.Text}");
        }
    }
}
```

`CheckAsync(text, room)` answers a `FilteredText`:

| Value | What it is |
|---|---|
| `Text` | The text after the filter, as room chat shows it. Spaces at the end stay. |
| `HasBannedWord` | True when the text you gave has a word that the hotel bans players for. The filter finds it also with spaces, dots and underscores between the letters. |

- With a room, the words that the owner of the room filters are replaced too, as in talk and shout in that room. This works only while the room is loaded. The call does not load a room.
- The call only checks. It does not count a banned word against the player and bans nobody.
- A text has at most 4,096 characters. The call throws `PluginCallException` with `CallError.Invalid` for a longer one.
- It is a call to the hotel, so a hook cannot use it.

The text of a chat line needs no check. The hotel filters it before `PlayerChatted`, and it filters a text that a [chat hook](hooks.md) changed.

## Test it

The fake hotel has no filtered words of its own. A test adds them:

- `hotel.AddFilteredWord(word, replacement)` adds a word to the filter of the hotel. It is also replaced inside a longer word.
- `hotel.AddBannedWord(word)` adds a word that the hotel bans players for.
- `FilteredWords` of a fake room has the words that the filter of the room replaces with "Bobba".

<!-- sample: docs/plugins/authors/samples/Guide.Tests/GuideTests.cs#filter -->
```csharp
[Fact]
public async Task TellRoomShowsTheFilteredTextAndRefusesABannedWord()
{
    await using var hotel = await FakeHotel.StartAsync<GuidePlugin>(options => options.Settings["daily_gift"] = "false");
    hotel.AddFilteredWord("darn", "***");
    hotel.AddBannedWord("badhotel");
    hotel.Rooms.AddRoom(Lobby).FilteredWords.Add("pizza");
    var frank = await hotel.LoginAsync("Frank");
    await hotel.EnterRoomAsync(frank, Lobby);

    await hotel.SayAsync(frank, ":tellroom darn good pizza");
    Assert.Equal("Frank: *** good Bobba", frank.Bubbles[^1].Text);

    await hotel.SayAsync(frank, ":tellroom come to bad hotel");
    Assert.Equal("This text has a word that is not allowed.", frank.Whispers[^1]);
}
```
