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
| `Text` | The text after the filter. Spaces at the end stay. Room chat leaves them out. |
| `HasBannedWord` | True when the text you gave has a word that the hotel bans players for. The filter finds it also with spaces, dots and underscores between the letters. |

- With a room, the words that the owner of the room filters are replaced too, as in talk and shout in that room. A whisper never gets the filter of the room. This works only while the room is loaded. The call does not load a room.
- The call only checks. It does not count a banned word against the player and bans nobody.
- A text has at most 4,096 characters. The call throws `PluginCallException` with `CallError.Invalid` for a longer one.
- The answer has at most 1 MB. A text can grow past that when the hotel has very long replacements. The call then throws with `CallError.Invalid` too.
- The call throws with `CallError.Unavailable` when the hotel has no word filter.
- It is a call to the hotel, so a hook cannot use it.

## Words that a player hides

A player can hide words from the chat of others with their own word filter. The player then reads "Bobba" in the place of such a word. `CheckAsync` does not know these words. Before the plugin shows a text of one player to others, ask what each reader sees:

<!-- sample: docs/plugins/authors/samples/Guide/WordFilter.cs#hide -->
```csharp
public sealed class TextBoard(IWordFilter filter)
{
    public async ValueTask ShowAsync(string text, IReadOnlyCollection<IPlayer> readers)
    {
        var hidden = await filter.HideForAsync(text, readers.Select(reader => reader.Id).ToList());

        foreach (var reader in readers) {
            await reader.BubbleAsync(hidden.GetValueOrDefault(reader.Id, text));
        }
    }
}
```

- The answer has the text as the player sees it, by player id. It has only the players who hide a word of the text, so most answers are empty.
- A player who is not online is not in the answer.
- The call leaves out the filters of the hotel and the room. Run the text through `CheckAsync` first, and then give the text of that answer to `HideForAsync`.
- One call takes all readers, at most 500. A text has at most 4,096 characters. The texts of the answer have at most 1 MB together. The call throws `PluginCallException` with `CallError.Invalid` for more.
- Without readers, the answer is empty and nothing goes to the hotel.
- The call throws with `CallError.Unavailable` when the hotel has no word filter.
- It is a call to the hotel, so a hook cannot use it.

`PlayerChatted.Text` still has the words that a reader hides. A text that the plugin makes from a line, such as a translation, can show a reader what they hide. To stop that, ask about the line too.

## Chat lines

The hotel filters a chat line before `PlayerChatted`, also when a [chat hook](hooks.md) changed the text. Two kinds of lines can still have filtered words:

- A line of a player with the permission key `chat.filter_bypass` is not filtered at all.
- A whisper gets the filter of the hotel, but not the filter of the room.

Run the text of a chat line through `CheckAsync` before the plugin shows it to other players, for example in another room or on a website.

## What a plugin can learn

A plugin cannot read the list of words, but it can try texts and compare the answers. In this way it can find the filtered and banned words of the hotel, and the filtered words of any loaded room. Do not show these words to players.

It can also find the words that an online player hides. Do not show these words to other players.

## Test it

The fake hotel has no filtered words of its own. A test adds them:

- `hotel.AddFilteredWord(word, replacement)` adds a word to the filter of the hotel. It is also replaced inside a longer word.
- `hotel.AddBannedWord(word)` adds a word that the hotel bans players for. The filter also replaces it with "bobba". `hotel.AddBannedWord(word, replacement)` takes another replacement.
- `player.HideWords(words)` sets the words that a fake player hides. A word has 3 to 30 characters. The method throws an `ArgumentException` for any other word.
- `FilteredWords` of a fake room has the words that the filter of the room replaces with "Bobba". A word has 1 to 15 characters. `Add` throws an `ArgumentException` for any other word.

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
