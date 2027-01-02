# The rooms API

`IRooms` lets queue code read rooms and change them for a player: place, move and pick up furni, create and copy rooms, change the owner, send a player to a room, add avatars without an account, and fire a Wired trigger. `IFurniDirectory` reads the furniture definitions of the hotel. Ask for them in a constructor.

Each call does what the hotel does for a player, with the same checks. A call is a call: it runs on the queue, never in a hook. The owner sees every change in the log category `Plugin.Audit`.

## The calls

| Call | What it does |
|---|---|
| `FindAsync(roomId)` | The id, name and owner of a room, or null when it does not exist. The room does not need to be loaded. |
| `SnapshotAsync(roomId)` | The whole room at one moment: size, tiles, avatars, furni, game and teams. Null when the room is not loaded. |
| `PlaceAsync(roomId, playerId, furni)` | Places furni from the inventory of the player. A `FurniToPlace` has a definition id, a tile, a rotation, and maybe a state and a height. A state is a number state that the furni has, such as `"1"`, and only for a furni whose state in the inventory is a number or empty. |
| `MoveAsync(roomId, playerId, furni)` | Moves and turns furni in the room. A `FurniToMove` has a furni id, a tile, a rotation, and maybe a `State` and a `Height`, with the same rules as for a placement. A move to the same tile and rotation that only changes the height or the state is fine. `State` and `Height` need SDK 1.1. |
| `PickUpAsync(roomId, playerId, furniIds)` | Picks furni up. Each furni goes back to the inventory of its owner. A player picks up their own furni without rights, and the furni of other players with rights in the room. |
| `CreateAsync(ownerId, name, model)` | Creates a room for a player and returns its id. |
| `CopyAsync(roomId, options)` | Copies a room for a new owner, with or without its furni. Wired boxes stay behind. |
| `SetOwnerAsync(roomId, newOwnerId)` | Gives a room to another player. |
| `SendPlayerAsync(playerId, roomId)` | Sends a player who is online to a room, as a staff summon does. |
| `AddTemporaryAvatarsAsync(roomId, avatars, tile, rotation)` | Adds avatars without an account to a loaded room and returns their ids. See [Temporary avatars](#temporary-avatars). Needs SDK 1.4. |
| `RemoveTemporaryAvatarsAsync(roomId, avatars)` | Removes temporary avatars of the plugin, or all of them without a list. Needs SDK 1.4. |
| `OrderTemporaryAvatarsAsync(roomId, orders)` | Makes temporary avatars of the plugin walk to a tile, say a line, or both. Needs SDK 1.4. |
| `FireTriggerAsync<TTrigger>(roomId, avatar, furni, key)` | Fires a Wired trigger of the plugin in a loaded room. |

A call waits at most 5 seconds for a room that is busy. Then it answers with `CallError.Unavailable`, and you can try it again. `SetOwnerAsync` has saved the new owner by then, but the loaded room shows the old one until you try again. `RemoveTemporaryAvatarsAsync` can have removed some of the avatars. The other calls have done nothing. A batch that meets a busy room stops there: the furni before it are done, and each furni after it is in `Failures`.

## Batches

`PlaceAsync`, `MoveAsync` and `PickUpAsync` take a batch of furni:

- A batch has 1 to 100 furni.
- The room must be loaded, and the player must be online and in that room.
- The emulator checks all values first: a definition id or furni id above zero, a tile from 0 to 1023, a rotation from 0 to 7, a state of at most 64 characters, and a height from 0 to 40. One bad value refuses the whole batch with `CallError.Invalid`.
- Then each furni runs on its own, in the order of the list, with the rules for the player: rights, the inventory, the furni limit of the room, and what fits on the tile. Other work of the room runs between two furni.
- The answer is a `BatchResult`: `Done` is how many furni worked, and `Failures` has one text for each furni that did not, as `index: reason`. The index is the place in the list, from 0.
- A furni with a height goes to that height, but never below the floor under the furni. A furni without a height goes on top of what is on the tile.
- A state must be a number state that the furni has, such as `"1"`, and the furni must have a number state or none. A move gives no state to a furni with a use of its own, such as a dice, a gate, a vending machine or a pressure plate. An empty state keeps the state of the furni. The room sees a new state at once.
- A wall furni cannot be placed or moved by a plugin, because a plugin gives a tile.
- The hooks `FurniPlacing` and `FurniMoving` are not asked, and no furni events are sent, for a batch of the plugin itself.

<!-- sample: docs/plugins/authors/samples/Guide/Rooms.cs#pickup -->
```csharp
[Command("pickupmine", Description = "Picks up your furni in this room")]
public sealed class PickUpMineCommand(IRooms rooms) : ICommand
{
    public async ValueTask ExecuteAsync(CommandContext context)
    {
        if (context.Player.RoomId is not { } roomId || await rooms.SnapshotAsync(roomId) is not { } room) {
            context.Reply("Go into a room first.");

            return;
        }

        // A batch has at most 100 furni.
        var mine = room.Furni.Where(furni => furni.OwnerId == context.Player.Id).Select(furni => furni.Id).Take(100).ToList();

        if (mine.Count == 0) {
            context.Reply("You have no furni in this room.");

            return;
        }

        var result = await rooms.PickUpAsync(roomId, context.Player.Id, mine);
        context.Reply($"Picked up {result.Done} furni.");

        foreach (var failure in result.Failures) {
            context.Reply(failure);
        }
    }
}
```

## Snapshots

A snapshot holds at most 1 MB, which is about 10,000 furni. A larger room answers with `CallError.Invalid`, not with a cut list. Tiles that are blocked in the room model are not in the list.

## Create and copy

- A room name has 3 to 25 characters, also after the word filter of the hotel.
- The model must be a room model that the owner may use, and the owner must have room for one more room.
- A copy takes the name, the settings and the decoration of the room, and the furni when `WithFurni` is true. The new owner owns the copied furni.
- A copy leaves out furni that can be exchanged for currency and limited furni, unless the owner set `Plugins:CopyKeepsValuables` in `config.json`. It always leaves out Wired boxes, furni with linked data, such as teleporters and trophies, and Builders Club furni. `FurniLeftOut` counts them.
- A room of a group keeps its owner.

<!-- sample: docs/plugins/authors/samples/Guide/Rooms.cs#copy -->
```csharp
public sealed record CopyArguments([Rest] string Name);

[Command("copyroom", Description = "Copies this room for you", Permission = Permissions.CopyRoom)]
public sealed class CopyRoomCommand(IRooms rooms) : ICommand<CopyArguments>
{
    public async ValueTask ExecuteAsync(CommandContext context, CopyArguments arguments)
    {
        if (context.Player.RoomId is not { } roomId) {
            context.Reply("Go into a room first.");

            return;
        }

        var copy = await rooms.CopyAsync(roomId, new(context.Player.Id, arguments.Name, WithFurni: true));
        context.Reply($"Your copy has {copy.FurniCopied} furni. {copy.FurniLeftOut} furni were left out.");
        await rooms.SendPlayerAsync(context.Player.Id, copy.Room);
    }
}
```

## Temporary avatars

A temporary avatar has no account. The room shows it as a player, or as a bot that also walks around by itself. A player can ride a horse of its own. Use them to fill a room, for example to test how a room runs with many avatars.

- A batch adds 1 to 100 avatars on one tile. Without a tile they come in at the door.
- A `TemporaryAvatar` has a name of 1 to 32 characters, a look and the gender `M` or `F`. An empty look gives a random look for the gender.
- A room holds at most 2,000 temporary avatars and the hotel 4,000. A horse counts as one more avatar. A batch that does not fit is refused with `CallError.Invalid`, and no avatar of it is added.
- A plugin removes and orders only its own avatars. An order for another avatar fails in the `BatchResult`.
- The emulator never saves them. They leave when the plugin stops or restarts, and when the room unloads. A snapshot does not list them.
- They do not send events: no `PlayerEnteredRoom`, `PlayerStepped` or `PlayerChatted`.

<!-- sample: docs/plugins/authors/samples/Guide/Rooms.cs#crowd -->
```csharp
[Command("crowd", Description = "Fills the room with avatars that walk and talk, or clears them")]
public sealed class CrowdCommand(IRooms rooms) : ICommand<CrowdCommand.Words>
{
    public sealed record Words(string Amount);

    public async ValueTask ExecuteAsync(CommandContext context, Words words)
    {
        if (context.Player.RoomId is not { } roomId) {
            context.Reply("Go into a room first.");

            return;
        }

        if (words.Amount == "clear") {
            context.Reply($"{await rooms.RemoveTemporaryAvatarsAsync(roomId)} avatars left.");

            return;
        }

        // A batch has at most 100 avatars. An empty look gives a random look.
        var amount = int.TryParse(words.Amount, out var asked) ? Math.Clamp(asked, 1, 100) : 10;
        var crowd = await rooms.AddTemporaryAvatarsAsync(roomId, [.. Enumerable.Range(1, amount).Select(n => new TemporaryAvatar($"Guest{n}"))]);
        await rooms.OrderTemporaryAvatarsAsync(roomId, [.. crowd.Select(avatar => new TemporaryAvatarOrder(avatar) { WalkTo = new(3, 3), Say = "Hello!" })]);
        context.Reply($"{crowd.Count} avatars came in.");
    }
}
```

## Fire a trigger

`FireTriggerAsync` fires a trigger of the plugin from queue code, for example after an event. The room must be loaded, and a given avatar or furni must be in it. A room without a box of that trigger drops the fire; that is no error. See [Wired boxes](wired.md).

`IPlayer.Avatar` is not available yet. It always throws `NotSupportedException`, and the build warns with `CS0618`. Take the avatar id of a player from `PlayerStepped.Avatar`, or from the avatar in `SnapshotAsync(roomId).Avatars` whose `PlayerId` is the player.

<!-- sample: docs/plugins/authors/samples/Guide/Furni.cs#goal -->
```csharp
public sealed class GoalBell(IRooms rooms, IPlayers players, TimeProvider clock) : IEventHandler<BallScored>
{
    public async ValueTask HandleAsync(BallScored e, EventContext context)
    {
        if (e.Ball.ItemName != "guide_ball") {
            return;
        }

        // Rings the bell trigger of this plugin in the room, with the team as the key.
        await rooms.FireTriggerAsync<Bell>(e.RoomId, key: (int)e.Team);

        if (e.Player != null) {
            await players.Actions.GiveCurrencyAsync(e.Player.Id, Currency.Duckets, 5, $"goal:{e.RoomId}:{e.Ball.Id}:{e.Player.Id}:{clock.GetUtcNow():yyyyMMddHHmm}");
        }
    }
}
```

## Furniture definitions

`IFurniDirectory.FindAsync` finds a definition by its id or by its item name. It answers null when the hotel has none. A `FurniDefinition` has the name, the kind, the size, the id that the client uses, and whether players can stack, walk and sit on it.

<!-- sample: docs/plugins/authors/samples/Guide/Rooms.cs#directory -->
```csharp
[Command("guidelamp", Description = "Gives you a guide lamp once")]
public sealed class GuideLampCommand(IFurniDirectory directory, IPlayers players) : ICommand
{
    public async ValueTask ExecuteAsync(CommandContext context)
    {
        if (await directory.FindAsync("guide_lamp") is not { } lamp) {
            context.Reply("This hotel has no guide lamp.");

            return;
        }

        var result = await players.Actions.GiveFurniAsync(context.Player.Id, lamp.Id, 1, OnceKey.Forever($"guide-lamp:{context.Player.Id}"));
        context.Reply(result == GrantResult.Done ? "A lamp is in your inventory." : "You got your lamp before.");
    }
}
```

## Errors

| Error | When |
|---|---|
| `CallError.NotFound` | The room or the player does not exist, the room is not loaded, or the player is not online. |
| `CallError.Invalid` | A value breaks a rule, the player is not in the room, the room name is too short or too long, or the snapshot is too large. |

`FindAsync`, `SnapshotAsync` and the directory answer null instead of `NotFound`.

## Test the rooms API

`hotel.Rooms` is a fake `IRooms` and `IFurniDirectory` with simple lists. A test adds rooms, furni, avatars and definitions, and reads what the plugin did. The batches have the same rules and the same `index: reason` texts as the emulator. `Fired` has the triggers that the plugin fired, and `Sent` the players it sent. `TemporaryAvatars` of a room has the temporary avatars that the plugin added, with their tile and what they said. A walk ends on its tile at once.

<!-- sample: docs/plugins/authors/samples/Guide.Tests/GuideTests.cs#rooms -->
```csharp
[Fact]
public async Task PickUpMineTakesOnlyTheFurniOfThePlayer()
{
    await using var hotel = await FakeHotel.StartAsync<GuidePlugin>(options => options.Settings["daily_gift"] = "false");
    var room = hotel.Rooms.AddRoom(Lobby);
    var frank = await hotel.LoginAsync("Frank");
    await hotel.EnterRoomAsync(frank, Lobby);
    room.Rights.Add(frank.Id);
    room.Furni.Add(new(new(5), 30, "chair", "default", new(1, 1), 1, 1, 1, 0, "", frank.Id));
    room.Furni.Add(new(new(6), 30, "chair", "default", new(2, 1), 1, 1, 1, 0, "", new(99)));

    await hotel.SayAsync(frank, ":pickupmine");

    Assert.Equal("Picked up 1 furni.", frank.Whispers[^1]);
    Assert.Equal(new FurniId(6), Assert.Single(room.Furni).Id);
    Assert.Equal(1, frank.Furni[30]);
}
```

<!-- sample: docs/plugins/authors/samples/Guide.Tests/GuideTests.cs#goal -->
```csharp
[Fact]
public async Task AGoalRingsTheBellAndRewardsThePlayer()
{
    await using var hotel = await FakeHotel.StartAsync<GuidePlugin>(options => options.Settings["daily_gift"] = "false");
    hotel.Rooms.AddRoom(Lobby);
    var frank = await hotel.LoginAsync("Frank");
    var ball = new FurniInfo(new(80), 31, "guide_ball", "guide_ball", new(4, 4), 1, 1, 0.5, 0, "0", new(99));

    await hotel.PublishAsync(new BallScored(Lobby.Id, ball, GameTeam.Blue, frank));

    Assert.Equal([new FiredTrigger(Lobby.Id, "guide_bell", null, null, (int)GameTeam.Blue)], hotel.Rooms.Fired);
    Assert.Equal(5, frank.Wallet[Currency.Duckets]);
}
```

The fake leaves Wired boxes out of a copy. It knows the boxes of the plugin and of the hotel, not those of other plugins. It checks rights, the owner of a furni, the inventory, wall furni, number states and the size of the room. It does not check how many states a furni has, the furni limit, stacking or the room models. A move without a height keeps the height of the furni, because the fake does not stack. The examples `examples/plugins/RoomCopy` and `examples/plugins/StackCopy` use the rooms API too.

A test of the `:crowd` command above:

<!-- sample: docs/plugins/authors/samples/Guide.Tests/GuideTests.cs#crowd -->
```csharp
[Fact]
public async Task CrowdAddsAvatarsThatWalkAndTalkAndClearsThem()
{
    await using var hotel = await FakeHotel.StartAsync<GuidePlugin>();
    var room = hotel.Rooms.AddRoom(Lobby);
    var frank = await hotel.LoginAsync("Frank");
    await hotel.EnterRoomAsync(frank, Lobby);

    await hotel.SayAsync(frank, ":crowd 3");

    Assert.Equal("3 avatars came in.", frank.Whispers[^1]);
    Assert.All(room.TemporaryAvatars, avatar =>
    {
        Assert.Equal(new Tile(3, 3), avatar.Tile);
        Assert.Equal("Hello!", Assert.Single(avatar.Said));
    });

    await hotel.SayAsync(frank, ":crowd clear");

    Assert.Equal("3 avatars left.", frank.Whispers[^1]);
    Assert.Empty(room.TemporaryAvatars);
}
```
