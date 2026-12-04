# Hooks

A hook answers a question before something happens, such as "may this player say this line?" or "may this player buy this?". A hook can stop the action, and the chat hook can change the text. Implement `IHook<THook>`.

The emulator asks a hook after its own checks have passed, so the hook sees only an action that the hotel would allow. A stopped action changes nothing.

| Hook | Asked when | The player gets the reason as |
|---|---|---|
| `PlayerChatting` | A player says a line in a room, after the checks for commands, mutes, flood and banned words. The hook can also change `Text`. | a whisper |
| `PlayerWalkRequested` | A player clicks a tile, or clicks a furni and walks to it. Walks that Wired, a teleporter or a staff command start are not asked. `SinceLastRequest` is the time since the last walk of this player that was let through. | a whisper |
| `FurniUsing` | A player uses a furni. A click that only walks the player to the furni is not asked; the use is asked when the player arrives. | a whisper |
| `FurniPlacing` | A player places a furni from the inventory, also a sticky note or a Builders Club furni. `Tile` and `Rotation` are what the player asked for. A stopped furni stays in the inventory, and the player also gets the error of a furni that cannot be placed there. A stopped sticky note gives no error. | a whisper |
| `FurniMoving` | A player moves or turns a furni. Furni that Wired, rollers, games or a push move are not asked. A stopped furni goes back to its place. | a whisper |
| `Purchasing` | A player buys an offer of the catalogue, a club offer or a gift, after the price check and before any currency is taken. `Amount` is how many times the offer is bought. A stopped purchase ends with a purchase error. | an alert |
| `RoomEntering` | A player enters a room, after the checks of the door, bans and a full room, and before the `PlayerEnteredRoom` event. A stopped entry closes the room as a refused entry does. | an alert |

Every hook stops the action with `Cancel(reason)`. An empty reason shows the player nothing. A purchase and a room entry give an alert, because the player may not be in a room.

A furni whose id or definition id does not fit the SDK is not asked about.

## A chat hook

<!-- sample: docs/plugins/authors/samples/Guide/Hooks.cs#chat -->
```csharp
[HookOptions(Order = 10)]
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
public sealed class ClickLimit : IHook<PlayerWalkRequested>
{
    public void Handle(PlayerWalkRequested e)
    {
        if (!e.Player.Has(Permissions.FastWalk) && e.SinceLastRequest < TimeSpan.FromMilliseconds(200)) {
            e.Cancel();
        }
    }
}
```

## A room entry hook

<!-- sample: docs/plugins/authors/samples/Guide/Hooks.cs#entry -->
```csharp
public sealed class VipRooms : IHook<RoomEntering>
{
    public void Handle(RoomEntering e)
    {
        var forVips = e.Room.Name.StartsWith("VIP", StringComparison.OrdinalIgnoreCase);

        if (forVips && e.Room.OwnerId != e.Player.Id && !e.Player.Has(Permissions.VipRooms)) {
            e.Cancel("This room is for VIPs.");
        }
    }
}
```

## Rules for a hook

A hook runs while the game waits for its answer. So:

- It has 2 ms. A hook that does not answer in time is skipped.
- The plugin makes its hook classes when it starts, so the first answer is short. When the constructor of a hook class throws, the log says so at the start, and the hook fails at each question.
- It cannot make calls. `WhisperAsync`, table reads and every other call throw `InvalidOperationException` in a hook. The hook then fails, also when it does not `await` the call or catches the error: its answer is dropped and the failure goes to the log. The build warns with `PLUS0001`, and the fake hotel throws in your test.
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

- `Order`: hooks with a lower number run first, like `order` of a hook in a client part. `Priority` is the old name of the same number, and is deprecated. Hooks with the same number run in the order of the plugin ids. Each hook sees the text as the hook before it left it. The first hook that cancels ends the question.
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

The fake hotel has a step for each hook: `SayAsync`, `WalkAsync`, `UseFurniAsync`, `PlaceFurniAsync`, `MoveFurniAsync`, `PurchaseAsync` and `EnterRoomAsync`. Each one asks the hooks, tells the player the reason, and returns a `HookResult`:

<!-- sample: docs/plugins/authors/samples/Guide.Tests/GuideTests.cs#entry -->
```csharp
[Fact]
public async Task OnlyVipsEnterAVipRoom()
{
    await using var hotel = await FakeHotel.StartAsync<GuidePlugin>();
    var frank = await hotel.LoginAsync("Frank");
    var vipLounge = new RoomInfo(new(5), "VIP lounge", new(99), "Owner");

    Assert.Equal(new HookResult(false, "This room is for VIPs."), await hotel.EnterRoomAsync(frank, vipLounge));
    Assert.Equal("This room is for VIPs.", frank.Alerts[^1]);

    frank.Grant("guide.vip_rooms");
    Assert.True((await hotel.EnterRoomAsync(frank, vipLounge)).Allowed);
}
```

A hook is a normal class, so you can also call `Handle` in a test with a `PlayerChatting` that you make yourself.
