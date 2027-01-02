# Furniture from plugins

A plugin can give a furni its own behaviour, make a ball with its own numbers, and add the furniture rows that its furni need.

## Furni interactions

A furni interaction decides what a furni does when a player uses it, walks on or off it, places it or moves it. Mark a class with `[FurniInteraction]` and implement `IFurniInteraction`. The name is the interaction name of the furni. It starts with the plugin id and an underscore, such as `guide_lamp`.

<!-- sample: docs/plugins/authors/samples/Guide/Furni.cs#interaction -->
```csharp
[FurniInteraction("guide_lamp")]
[FurniDefinition("guide_lamp", PublicName = "Guide lamp", CanStack = false)]
public sealed class GuideLamp : IFurniInteraction
{
    public void OnUse(FurniUse use, RoomActions actions)
    {
        if (use.HasRights) {
            actions.SetState(use.Furni.Id, use.Furni.State == "1" ? "0" : "1");
        }
        else {
            actions.Whisper(use.Avatar.Id, "Only a player with rights can switch this lamp.");
        }
    }

    public void OnWalkOn(FurniStep step, RoomActions actions) => actions.Effect(step.Avatar.Id, 12);

    public void OnWalkOff(FurniStep step, RoomActions actions) => actions.Effect(step.Avatar.Id, 0);
}
```

### The steps

| Step | When the emulator asks it |
|---|---|
| `OnUse(FurniUse, actions)` | A player uses the furni. `Request` is the number that the client sent, and `HasRights` tells if the player has rights in the room. |
| `OnWalkOn(FurniStep, actions)` | An avatar steps onto the furni, also when Wired moves it there. |
| `OnWalkOff(FurniStep, actions)` | An avatar steps off the furni, also when Wired moves it away. |
| `OnPlace(FurniPlacement, actions)` | A player places the furni in a room. |
| `OnMove(FurniMove, actions)` | A player moves or turns the furni. `From` and `FromRotation` are where it was. A move by Wired, a roller or a game is not asked. |

- The emulator asks only the steps that the class implements itself. A class implements at least one step.
- A step that the class does not implement does what a plain furni does: a use switches the state of the furni.
- A step runs while the room waits, like a [hook](hooks.md). It has 2 ms and cannot make calls. Hand slow work to `IPluginQueue`.
- `Needs` on `[FurniInteraction]` has no effect yet. Each step brings the furni and the avatar or the player.

### The answer

A step answers with actions on `RoomActions`, the same list as a [Wired effect](wired.md#the-actions-of-an-effect), with these differences:

- `JoinTeam`, `LeaveTeam` and `AddScore` do nothing in an interaction.
- `SetState` writes any text into a furni of an interaction of this plugin, such as the furni of the step. Any other furni takes only a number state that it has, and a Wired box takes none.
- `FireTrigger` fires only triggers of the same plugin.

### While the plugin is off

The furni is a plain furni: a use switches its state as the hotel does for a furni without an interaction. A step that comes too late, or that throws, changes nothing.

### Example: a helicopter

A plugin can make a new type of furni, for example for a role play hotel. The interaction name is the type. This helicopter takes off and lands when a player uses it, and gives the avatars on board an effect:

<!-- sample: docs/plugins/authors/samples/Guide/Furni.cs#helicopter -->
```csharp
[FurniInteraction("guide_helicopter")]
[FurniDefinition("guide_helicopter", PublicName = "Helicopter", Width = 2, Length = 2, CanWalk = true)]
public sealed class Helicopter : IFurniInteraction
{
    public void OnUse(FurniUse use, RoomActions actions)
    {
        var takeOff = use.Furni.State != "flying";
        actions.SetState(use.Furni.Id, takeOff ? "flying" : "landed");
        actions.Say(use.Avatar.Id, takeOff ? "Lift off!" : "Touch down.");
    }

    public void OnWalkOn(FurniStep step, RoomActions actions) => actions.Effect(step.Avatar.Id, 70);

    public void OnWalkOff(FurniStep step, RoomActions actions) => actions.Effect(step.Avatar.Id, 0);
}
```

- The state `flying` or `landed` is text, because the furni belongs to an interaction of this plugin. The client shows the state that the furni has in its assets.
- To give an existing furni this behaviour, set its `interaction_type` in the table `furniture` to `guide_helicopter`, then run `:update items` in the hotel.
- A step runs only when a player does something. To react to other players, combine the furni with [Wired boxes](wired.md) of the plugin.

## Balls

A ball is a furni that players kick. Mark a class with `[FurniBall]` and implement `IFurniBall`. The class gives the numbers of the ball:

<!-- sample: docs/plugins/authors/samples/Guide/Furni.cs#ball -->
```csharp
[FurniBall("guide_ball")]
[FurniDefinition("guide_ball", PublicName = "Guide ball", CanWalk = true, CanStack = false)]
public sealed class GuideBall(ISettings<GuideSettings> settings) : IFurniBall
{
    public BallParameters Parameters => new()
    {
        KickPower = settings.Value.BallKickPower,
        StepMilliseconds = 400,
        States = ["0", "5", "4", "3", "2", "1"],
        AvatarBounce = 2,
    };
}
```

| Number | Default | Allowed |
|---|---|---|
| `KickPower`: tiles of a kick | 6 | 1 to 20 |
| `DribblePower`: tiles of a dribble, a step into the ball during a walk | 1 | 1 to 20 |
| `StepMilliseconds`: the wait between two moves of a slow ball. A faster ball waits this time divided by its speed | 500 | 60 to 2,000 |
| `States`: the furni state for each speed, from speed 0 up. Without it the hotel uses its own states | none | at most 32 states of at most 64 characters |
| `AvatarPass`, `AvatarStop`, `AvatarBounce`: the weights of what the ball does at an avatar in its way | 1 each | 0 to 100 each, and at least one above 0 |
| `MaxTurns`: how many times the ball turns around at a blocked tile in one move | 2 | 1 to 8 |
| `GoalFlashMilliseconds`: how long a goal flashes | 2,000 | 0 to 10,000 |

- The emulator reads the numbers when the plugin starts, and again after the owner changed a setting of the plugin. So a ball can take its numbers from [settings](settings-and-texts.md).
- Numbers that break a rule are not used, and the log says why.
- No plugin code runs while the ball moves. A ball keeps its last numbers while its plugin is off.
- A goal is the event `BallScored`. It comes for every ball of the hotel, also for balls of other plugins.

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

## Furniture rows

`[FurniDefinition]` on the class of an interaction, a ball or a Wired box declares the furniture row of its furni:

- When the plugin starts, the emulator adds the row to the table `furniture`, when no furni has that item name yet. A row of the hotel is never changed.
- The row gets the interaction name of the class and the next free sprite id of its kind, from 900,000,000 up. So a furni that the owner imports later never gets the same id. The client needs a furni with that sprite id.
- A wall row (`Kind = FurniKind.Wall`) is only for a furni interaction. A Wired box and a ball are floor furni, and the emulator refuses a wall row for them.
- The item name follows the rule of the names: the plugin id, an underscore, then lower-case letters, digits and underscores, 64 characters at most.
- A public name has at most 56 characters. A furni is 1 to 32 tiles wide and long.
- `Kind`, `Width`, `Length`, `CanWalk`, `CanSit` and `CanStack` set the row. `CanStack` is true by default.
- The row stays in the table `furniture` while the plugin is off. When the owner [uninstalls the plugin and deletes its data](uninstalling.md), the row goes only when nothing in the hotel points at it. Selling the furni stays the choice of the owner.
- A row on a class without an interaction, a ball or a Wired box is not added, and the log says so.

Plugin code finds a definition with `IFurniDirectory`. See [The rooms API](rooms.md#furniture-definitions).

## Names stay

The emulator keeps every interaction and ball in the table `plugin_registrations`. A name keeps its kind. `plugins forget <id>` removes them after the owner took an uploaded plugin out of the folder. After that a ball moves with the numbers of the hotel until the next start, then it is a plain furni.

## Test furniture

The fake hotel runs a step of an interaction and returns its actions as a list of `RoomAction`. It returns null when the emulator would not ask the plugin. An action that the emulator drops, such as `AddScore` or an effect above 99,999, is not in the list, and `hotel.Log` has a warning that says why. `hotel.Balls` has the numbers of the balls, and `hotel.FurnitureRows` the rows that the emulator would accept:

<!-- sample: docs/plugins/authors/samples/Guide.Tests/GuideTests.cs#furni -->
```csharp
[Fact]
public async Task TheLampSwitchesForAPlayerWithRights()
{
    await using var hotel = await FakeHotel.StartAsync<GuidePlugin>();
    var lamp = new FurniInfo(new(70), 30, "guide_lamp", "guide_lamp", new(2, 2), 1, 1, 1, 0, "0", new(99));
    var frank = new AvatarInfo(new(4), new(1), "Frank", new(2, 2), 0, 2, GameTeam.None, 0, 0, false);

    var withRights = await hotel.UseInteractionAsync(new(Lobby.Id, lamp, frank, 0, HasRights: true));
    var without = await hotel.UseInteractionAsync(new(Lobby.Id, lamp, frank, 0, HasRights: false));

    Assert.Equal([new RoomAction("SetState", Furni: lamp.Id, Text: "1")], withRights);
    Assert.Equal("Whisper", Assert.Single(without!).Kind);
    Assert.Null(await hotel.PlaceInteractionAsync(new(Lobby.Id, lamp, new(1))));
    Assert.Contains(hotel.FurnitureRows, row => row is { ItemName: "guide_lamp", PublicName: "Guide lamp", CanStack: false });
}
```

<!-- sample: docs/plugins/authors/samples/Guide.Tests/GuideTests.cs#ball -->
```csharp
[Fact]
public async Task TheBallTakesItsKickPowerFromTheSettings()
{
    await using var hotel = await FakeHotel.StartAsync<GuidePlugin>();

    await hotel.ChangeSettingAsync("ball_kick_power", "9");

    Assert.Equal(9, hotel.Balls["guide_ball"].KickPower);
}
```

The example `examples/plugins/CustomBall` has another ball.
