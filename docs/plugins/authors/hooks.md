# Hooks

A hook answers a question before something happens: "may this player say this line?" or "may this player walk there?". A hook can stop the action, and the chat hook can change the text. Implement `IHook<THook>`.

The emulator asks hooks today for two actions:

| Hook | Asked when | What the hook can do |
|---|---|---|
| `PlayerChatting` | A player says a line in a room. The hotel checks commands, mutes, flood and banned words first. | `Cancel(reason)`, or change `Text`. |
| `PlayerWalkRequested` | A player clicks a tile, or clicks a furni and walks to it. Walks that Wired, a teleporter or a staff command start are not asked. | `Cancel(reason)`. `SinceLastRequest` is the time since the last walk of this player that was let through. |

The SDK has more hook types. The emulator does not ask them yet. A plugin that has a handler for one of them still loads, and its log says that the emulator does not send it yet.

## A chat hook

<!-- sample: docs/plugins/authors/samples/Guide/Hooks.cs#chat -->
```csharp
[HookOptions(Priority = 10)]
public sealed class NoShouting : IHook<PlayerChatting>
{
    public void Handle(PlayerChatting e)
    {
        if (e.Kind == ChatKind.Shout && e.Text.Length > 20) {
            e.Text = e.Text.ToLowerInvariant();
        }

        if (e.Text.Contains("spam", StringComparison.OrdinalIgnoreCase)) {
            e.Cancel("Please do not spam.");
        }
    }
}
```

- `Cancel("Please do not spam.")` stops the line. The player gets the reason as a whisper. Without a reason the player gets nothing.
- A changed `Text` is what the room sees. The hotel filters it like the text of a player.
- An empty `Text` stops the line.
- The chat log keeps what the player typed.

## A walk hook

<!-- sample: docs/plugins/authors/samples/Guide/Hooks.cs#walk -->
```csharp
[PermissionKey("guide.fast_walk", Description = "Walks without the click limit")]
public sealed class ClickLimit : IHook<PlayerWalkRequested>
{
    public void Handle(PlayerWalkRequested e)
    {
        if (!e.Player.Has("guide.fast_walk") && e.SinceLastRequest < TimeSpan.FromMilliseconds(200)) {
            e.Cancel();
        }
    }
}
```

## Rules for a hook

A hook runs while the game waits for its answer. So:

- It has 2 ms. A hook that does not answer in time is skipped.
- It cannot make calls. `WhisperAsync`, table reads and every other call throw `InvalidOperationException` in a hook.
- It may read player data, settings, texts, `Has` and `Number`. These are local reads.
- Several hooks can run at the same time. Protect state that hooks share with a lock.

Work that needs calls goes to the plugin's queue. The queue runs it after the hook has answered:

<!-- sample: docs/plugins/authors/samples/Guide/Hooks.cs#queue -->
```csharp
public sealed class ThankYou(IPluginQueue queue) : IHook<PlayerChatting>
{
    public void Handle(PlayerChatting e)
    {
        if (e.Text.Equals("thanks", StringComparison.OrdinalIgnoreCase)) {
            // A hook cannot make calls. The queue runs this after the hook has answered.
            queue.Post(async _ => await e.Player.WhisperAsync("You are welcome!"));
        }
    }
}
```

## Order and failures

`[HookOptions]` sets two things:

- `Priority`: hooks with a lower number run first. Hooks with the same number run in the order of the plugin ids. Each hook sees the text as the hook before it left it. The first hook that cancels ends the question.
- `CancelOnError`: a hook that throws or does not answer in time is skipped. With `CancelOnError = true` the action stops instead.

While the plugin is not running, its hooks are not asked, also hooks with `CancelOnError`. A hotel where nobody can chat is worse than a missing check.

## Test a hook

<!-- sample: docs/plugins/authors/samples/Guide.Tests/GuideTests.cs#hooks -->
```csharp
[Fact]
public async Task TheChatHookStopsSpamAndTheWalkHookLimitsClicks()
{
    await using var hotel = await FakeHotel.StartAsync<GuidePlugin>();
    var frank = await hotel.LoginAsync("Frank");
    await hotel.EnterRoomAsync(frank, Lobby);

    var line = await hotel.SayAsync(frank, "buy my spam");

    Assert.Equal(ChatOutcome.Stopped, line.Outcome);
    Assert.Equal("Please do not spam.", frank.Whispers[^1]);

    Assert.True((await hotel.WalkAsync(frank, new(2, 3))).Allowed);
    Assert.False((await hotel.WalkAsync(frank, new(4, 3))).Allowed);

    await hotel.AdvanceAsync(TimeSpan.FromMilliseconds(200));
    Assert.True((await hotel.WalkAsync(frank, new(4, 3))).Allowed);
}
```

A hook is a normal class, so you can also call `Handle` in a test with a `PlayerChatting` that you make yourself.
