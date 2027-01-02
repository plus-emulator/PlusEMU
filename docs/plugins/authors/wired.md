# Wired boxes

A plugin can add its own Wired boxes: effects, conditions and triggers. A room owner puts them in a stack with the boxes of the hotel. The box runs in the plugin, and the emulator does what the box answers.

## How a box works

- A box is a class with `[WiredEffect]`, `[WiredCondition]` or `[WiredTrigger]`, and the interface of its kind.
- The name in the attribute is the interaction name of the box furni. It starts with the plugin id and an underscore, such as `guide_give_points`. It has 1 to 64 lower-case letters, digits and underscores, and the hotel must not use it already.
- When the stack runs, the emulator asks the plugin. The box gets a `WiredHook` with the settings of the box and the parts of the room it asked for.
- An effect answers with actions. A condition answers true or false. A trigger has no code: the plugin fires it.

A box runs while the room waits, like a [hook](hooks.md). So it has 2 ms, it is synchronous, and it cannot make calls. It may read player data, settings, texts and permission keys. It hands slow work to `IPluginQueue`.

## An effect

<!-- sample: docs/plugins/authors/samples/Guide/Wired.cs#effect -->
```csharp
[WiredEffect("guide_give_points", Needs = HookContext.Actor)]
public sealed class GivePointsEffect(IPluginQueue queue, Points points) : IWiredEffect
{
    private static readonly NumberField Amount = new("Points", 0, 1, 100, 10);

    public WiredEditor Editor => WiredEditor.Form(Amount, new AvatarSourceField("Give to"), new DelayField("Delay"));

    public void Run(WiredHook hook, RoomActions actions)
    {
        if (hook.Actor is not { PlayerId: { } player } actor) {
            return;
        }

        var amount = hook.Settings.Number(Amount.Slot, Amount.Default);
        actions.Whisper(actor.Id, $"You got {amount} points.");

        // A box cannot make calls. The queue writes the points after the box has answered.
        queue.Post(async _ => await points.AddAsync(player, amount));
    }
}
```

`Else = true` in `[WiredEffect]` makes an effect that runs when the conditions of the stack fail.

The room owner chooses in the field "Give to" which avatars the box gets: the avatar of the event, the avatars of the selectors, or the avatars of the signal. When the box gets several avatars, the plugin runs `Run` once for each avatar, with that avatar as `Actor`. All actions of these runs form one answer.

## A condition

<!-- sample: docs/plugins/authors/samples/Guide/Wired.cs#condition -->
```csharp
[WiredCondition("guide_visited_often", Needs = HookContext.Actor)]
public sealed class VisitedOften(IPlayers players) : IWiredCondition
{
    private static readonly NumberField MinVisits = new("Visits at least", 0, 1, 1000, 5);

    public WiredEditor Editor => WiredEditor.Form(MinVisits);

    public bool Check(WiredHook hook) =>
        hook.Actor?.PlayerId is { } id && players.Find(id) is { } player && player.Data<Visits>().Count >= hook.Settings.Number(MinVisits.Slot, MinVisits.Default);
}
```

When the stack asks a condition about several avatars, for example the avatars of its avatar source, the plugin calls `Check` once for each avatar, with that avatar as `Actor`. One avatar that passes is enough.

## A trigger

A trigger starts its stack when the plugin fires it. An effect fires it with `actions.FireTrigger`:

<!-- sample: docs/plugins/authors/samples/Guide/Wired.cs#trigger -->
```csharp
[WiredTrigger("guide_bell", MatchSlot = 0)]
public sealed class Bell : IWiredTrigger
{
    public WiredEditor Editor => WiredEditor.Form(new NumberField("Bell", 0, 1, 9, 1));
}

[WiredEffect("guide_ring_bell", Needs = HookContext.Actor)]
public sealed class RingBell : IWiredEffect
{
    public WiredEditor Editor => WiredEditor.Form(new NumberField("Bell", 0, 1, 9, 1));

    public void Run(WiredHook hook, RoomActions actions) => actions.FireTrigger<Bell>(hook.Actor?.Id, key: hook.Settings.Number(0, 1));
}
```

- `MatchSlot = 0` lets the trigger start its stack only when the key of the fire equals the number in slot 0 of the box. Without `MatchSlot` every key starts it.
- A plugin fires only its own triggers.
- Queue code, such as an event handler, fires a trigger with `IRooms.FireTriggerAsync<TTrigger>(roomId, avatar, furni, key)`. See [The rooms API](rooms.md).

## What a box asks for

`Needs` in the attribute of an effect or a condition says which parts of the room the box gets. The settings of the box and the event that started the stack always come.

| `HookContext` | What `WiredHook` then has |
|---|---|
| `Actor` | `Actor`: the avatar that caused the event. A box with an `AvatarSourceField` gets the avatars of its source instead, one avatar for each run. |
| `EventFurni` | `EventFurni`: the furni that caused the event. |
| `Selection` | `SelectedAvatars` and `SelectedFurniIds`: what the selectors of the stack picked. |
| `PickedFurni` | `PickedFurni`: the furni that the room owner picked in the box, with position and state. |
| `AvatarsOnPicked` | In `Avatars`: the avatars on every tile that the picked furni cover, the base tile included. |
| `AvatarsNearPicked` | In `Avatars`: the avatars on and around the tiles of the picked furni, also on a diagonal. |
| `Teams` | `Teams` and `GameRunning`: the teams with their scores and members. |
| `RoomAvatars` | In `Avatars`: every avatar in the room. Use it only when you need it: a full room sends much data. |

Combine flags with `|`, such as `HookContext.Actor | HookContext.PickedFurni`. Parts that the box did not ask for are empty.

`hook.Event.Kind` names the kind of event that started the stack. The names stay the same in every version. Compare them with the constants of `WiredEventKinds`, such as `WiredEventKinds.WalksOnFurni`. When a trigger of a plugin started the stack, the kind is `WiredEventKinds.PluginTrigger` and `hook.Event.PluginTrigger` has the name of the trigger.

## The editor of a box

The room owner sets up a box in an editor window. `Editor` says which one. Without it, the box has an empty form.

- `WiredEditor.Form(fields)`: the client builds the window from the fields. It needs no client code.
- `WiredEditor.Existing("wf_act_teleport_to")`: the box uses the editor of a box of the hotel of the same kind. Some boxes of the hotel cannot lend their editor, for example the snapshot boxes. The emulator refuses those, and the log says so.
- `WiredEditor.Client("guide.editor", fields)`: the client part of the plugin draws the editor. The fields still check what the owner saves.

| Field | Stored as | Rule |
|---|---|---|
| `NumberField(label, slot, min, max, default)` | A number in a slot | Each number, check, choice and team field has its own slot from 0 to 15. |
| `CheckField(label, slot, default)` | 0 or 1 in a slot | |
| `ChoiceField(label, slot, options, default)` | The number of the option in a slot | 1 to 32 options. |
| `TeamField(label, slot)` | 1 to 4 in a slot | Read it with `Settings.Team(slot)`. |
| `TextField(label, maxLength)` | `Settings.Text` | One per box, 1 to 1,000 characters. |
| `FurniPickerField(label, max)` | `Settings.FurniIds` | One per box, 1 to 20 furni. |
| `AvatarSourceField`, `FurniSourceField` | Where the box takes avatars or furni from. The avatars come as `Actor`, one for each run, when the box has `Needs = HookContext.Actor`. The room owner picks the source in the editor: the avatar of the event, a selector or a signal. In a stack with the click trigger or the bot trigger, the avatar of that trigger is a choice too. | One of each per box. |
| `DelayField(label)` | `Settings.Delay` | Effects only. |

A box has at most 24 fields, and a label has at most 100 characters. Read a number with `hook.Settings.Number(slot, fallback)`. The fallback counts for a box that was saved before the field existed.

## The actions of an effect

An effect answers with actions on `RoomActions`. The emulator checks each action and does it the way the boxes of the hotel do.

| Action | What it does |
|---|---|
| `Teleport(avatar, furni)` | Teleports an avatar to a floor furni. |
| `MoveAvatar(avatar, tile)` | Moves an avatar to a tile. |
| `SetState(furni, state)` | Sets the state of a furni, at most 64 characters. A furni of an interaction of this plugin takes any text. Any other furni takes only a number state that it has, as the Toggle State box gives it. A Wired box takes no state. |
| `MoveFurni(furni, tile, rotation)` | Moves a floor furni, and turns it to a rotation from 0 to 7 when one is given. |
| `Effect(avatar, effectId)` | Gives an avatar an effect, 0 to 99,999. |
| `HandItem(avatar, itemId)` | Gives an avatar a hand item, 0 to 99,999. |
| `Whisper(avatar, text)`, `Say(avatar, text)` | Shows a message, 1 to 400 characters. |
| `Alert(avatar, text)` | Shows an alert to a player, 1 to 400 characters. |
| `JoinTeam(avatar, team)`, `LeaveTeam(avatar)` | Puts an avatar into a game team, or takes it out. The team is not `GameTeam.None`. |
| `AddScore(team, points)` | Adds -1,000 to 1,000 points to a team that is not `GameTeam.None`, not 0. |
| `FireTrigger<TTrigger>(avatar, furni, key)` | Fires a trigger of the plugin. |
| `Collision(avatar, furni)` | Raises the collision trigger of the hotel. |

An answer has at most 256 actions. An action may name only avatars and furni that are in the room. The emulator drops an action with a value outside these rules, without an error.

## Skipped

A box is skipped when the plugin is not running, does not answer in time, throws, or a time budget is used up. Then:

- A skipped effect does nothing.
- A skipped condition stops the whole stack. Neither its actions nor its "else" actions run.
- A trigger is never skipped, because it has no code.

A skip is never an error for the room or the player. The owner sees skipped and late answers in `plugins info <id>`.

## Put a box in the hotel

A box needs a furni whose interaction type is the box name. There are two ways:

- Put `[FurniDefinition("guide_give_points", PublicName = "Effect: give points")]` on the box class. When the plugin starts, the emulator adds that row to the table `furniture`, when no furni has that item name yet. See [Furniture from plugins](furniture.md).
- Or the owner adds a row to the table `furniture` by hand, with the box name as `interaction_type`. The hotel reads that table at the start and with the command `:update items`, not with `plugins reload`. So the owner then runs `:update items` in the hotel, or restarts the hotel.

When the plugin starts, the emulator makes every furni with a box name a Wired box. The owner then gives the furni to players, for example in the catalogue. The client needs a furni with the sprite id of the row.

## Boxes stay

- The emulator keeps every box that a plugin registered, in the table `plugin_registrations`. While the plugin is off, its furni stay Wired boxes and keep their settings. They are skipped.
- A box keeps its kind: an effect stays an effect.
- A new version of the plugin can change the fields. A box in a loaded room keeps its old fields until the room loads again. A stored value that no longer fits a field gets the default of the field.
- When the owner takes an uploaded plugin out of the folder, `plugins forget <id>` removes its boxes. It refuses while the plugin runs. Their furni then load as unknown boxes. The boxes of a marketplace plugin go when the owner [deletes its data](uninstalling.md).

## Test a box

The fake hotel does not run Wired. It puts each box class in the plugin's container, so a test can take a box and call `Run` or `Check` with a `WiredHook` that it makes.

The fake checks each box as the emulator does when the plugin starts: the interface of the attribute, the editor and the fields. A box that the emulator refuses gets a warning in `hotel.Log`, and its furniture row is not in `hotel.FurnitureRows`. The fake does not know which boxes of the hotel can lend their editor to `WiredEditor.Existing`.

<!-- sample: docs/plugins/authors/samples/Guide.Tests/GuideTests.cs#wired -->
```csharp
[Fact]
public async Task TheConditionCountsTheVisitsOfTheActor()
{
    await using var hotel = await FakeHotel.StartAsync<GuidePlugin>();
    var frank = await hotel.LoginAsync("Frank");
    var condition = (VisitedOften)hotel.Services.GetService(typeof(VisitedOften))!;
    var actor = new AvatarInfo(new(1), frank.Id, "Frank", new(2, 2), 0, 2, GameTeam.None, 0, 0, false);

    Assert.True(condition.Check(Hook(actor, minVisits: 1)));
    Assert.False(condition.Check(Hook(actor, minVisits: 2)));
}

private static WiredHook Hook(AvatarInfo actor, int minVisits) => new(Lobby.Id, new([minVisits], "", [], TimeSpan.Zero),
    new(WiredEventKinds.WalksOnFurni, "", GameTeam.None, 0, "", 0), actor, null, [], [], [], [], false, []);
```

For an effect, `hotel.NewActions()` gives a `RoomActions` that keeps each action as a `RoomAction`, with the checks of the plugin process: at most 256 actions, and only triggers of the plugin. An action that the emulator drops for its values is not in the list, and `hotel.Log` has a warning that says why. The fake does not check that avatars and furni are in the room.

`hotel.RunEffectAsync<TEffect>(hook, avatars)` runs an effect as the plugin process does. With avatars, as from an avatar source, it runs the effect once for each avatar. It returns the actions of the answer, or null when the emulator did not take the box:

<!-- sample: docs/plugins/authors/samples/Guide.Tests/GuideTests.cs#effect -->
```csharp
[Fact]
public async Task TheEffectGivesPointsToEachAvatarOfItsSource()
{
    await using var hotel = await FakeHotel.StartAsync<GuidePlugin>(options => options.Settings["daily_gift"] = "false");
    var ann = await hotel.LoginAsync("Ann");
    var frank = await hotel.LoginAsync("Frank");
    var hook = new WiredHook(Lobby.Id, new([5], "", [], TimeSpan.Zero), new(WiredEventKinds.UsesFurni, "", GameTeam.None, 0, "", 0),
        null, null, [], [], [], [], false, []);

    // The room owner chose a selector as the avatar source, and it picked Ann and Frank. The effect runs once for each.
    var actions = await hotel.RunEffectAsync<GivePointsEffect>(hook, Avatar(ann, 1), Avatar(frank, 2));

    Assert.Equal([new AvatarId(1), new AvatarId(2)], actions!.Select(action => action.Avatar!.Value));
    Assert.Equal(5, (await hotel.Storage.Table<PointsRow>().GetAsync(frank.Id))!.Points);
}

private static AvatarInfo Avatar(FakePlayer player, int id) => new(new(id), player.Id, player.Name, new(2, 2), 0, 2, GameTeam.None, 0, 0, false);
```

The fake also drops a `SetState` that the emulator would drop, when it knows the furni: from the hook, or from `hotel.Rooms`. It does not know how many states a furni has, or the boxes of other plugins.

More boxes are in the examples `examples/plugins/CollisionWired` and `examples/plugins/TeamWired`.
