# Wired boxes and furniture interactions from plugins - design note

Status: built. Sections 2 to 11 are in the code, with furniture rows from plugins and the rooms API. File and line numbers refer to the code at the time of writing. Section 13 lists where the code settled a point differently from the text above it, and section 12 has the answers to the open questions that the code settled.

## 1. The decisions in short

| # | Topic | Decision |
|---|---|---|
| 1 | Proxy boxes | Three classes stand for every plugin box: `WiredPluginEffect`, `WiredPluginCondition` and `WiredPluginTrigger`. All extend `WiredModernBox`, so they use the configured runtime path of the engine. `WiredComponent.CreateConfiguredBox` makes them when the descriptor has a plugin id. Settings live in `wired_item_configurations`, like built-in boxes |
| 2 | Registry | `WiredBoxRegistry` gets a second table for plugin entries, keyed by interaction name only. A new table `plugin_registrations` keeps every entry, with its editor code, until the owner removes it. It is read before the item definitions load |
| 3 | Context | A box declares what it needs from a closed list of flags. The proxy reads only those parts from the `WiredRuntimeContext` and the room. A typical hook message is about 0.5 to 1.5 KB |
| 4 | Actions | A closed list of 13 actions. Each action calls the same engine function as the built-in box that does the same thing |
| 5 | Skipped | A new result type `WiredConditionResult { Failed, Passed, Skipped }`. A skipped condition ends the firing in `EvaluateFiring` before any action or "else" action is chosen |
| 6 | Triggers | A new event kind `WiredEventKind.Plugin` with an event name. A plugin trigger matches the name and an optional key, with no hook. A room without a plugin trigger of that name drops the event before it is built |
| 7 | Waiting | Effects and conditions wait inside the engine pass, on the thread that runs it. One gate, `PluginHookGate`, checks the room budget and the process budget before each wait. Triggers never wait |
| 8 | Editors | Plugin boxes get a branch in `WiredNativeEditorProjection` that reads the plugin's field list. Codes 20000 to 29999 in each of the trigger, action and condition code spaces belong to plugins |
| 9 | Furniture | `ItemInteractorFactory` looks up the interaction name in a plugin table before the enum switch. Walk-off and move get call sites. A plugin ball is a definition with `InteractionType.Football` and its own `BallParameters` |
| 10 | SDK | Attributes on small classes, typed ids, a context flag set, one hook view and one action builder. No emulator type crosses the line |

The rest of this note gives the details, the types that change and the reasons.

## 2. Proxy boxes

**Decision.** One class per kind, in a new folder `HabboHotel/Items/Wired/Plugins/`:

| Class | Base and interfaces | Runs |
|---|---|---|
| `WiredPluginBox` (abstract) | `WiredModernBox` | Holds the plugin id and the box name. Builds the hook message. Calls `PluginHookGate` |
| `WiredPluginEffect` | `WiredPluginBox`, `IWiredContextualAction` | Sends the hook when the effect runs, then applies the returned actions |
| `WiredPluginCondition` | `WiredPluginBox`, new `IWiredTriStateCondition` | Sends the hook and returns `Passed`, `Failed` or `Skipped` |
| `WiredPluginTrigger` | `WiredPluginBox`, `IWiredContextualTrigger` | Matches `WiredEventKind.Plugin` events by name. Sends no hook |

**How it is created from an item.**

1. A room loads a furni, or a player places one. `RoomItemHandling.cs:441`, `RoomItemPlacementService.cs:185` and `BuildersClubService.cs:129` call `WiredComponent.LoadWiredBox(item)` when `item.IsWired` is true.
2. `WiredComponent.DescriptorOf(item)` (`WiredComponent.cs:557`) reads `ItemDefinition.WiredDescriptor`. That property (`ItemDefinition.cs:45`) also asks the plugin table of the registry, with `InteractionName` only.
3. `WiredComponent.CreateConfiguredBox` (`WiredComponent.Runtime.cs:70`) gets a new first branch: when `descriptor.PluginId` is set, it creates the proxy that fits `descriptor.Category` (`Trigger`, `Action` or `Condition`). Other categories of a plugin entry are refused at registration, so they never reach this point.
4. The default settings come from `WiredNativeEditorProjection.DefaultRuntime`, as for built-in boxes. The plugin branch of the projection (section 9) makes them from the field defaults.

**How it finds its plugin.** The proxy keeps only the box name. On each call `PluginHookGate` asks the plugin manager for the live binding of that name: which process serves it and under which handler number. A missing binding means "not running", and the call is skipped at once. So a plugin restart or reload never rebuilds a box in a room.

**Where its settings are stored and loaded.** In `wired_item_configurations`, as a schema 2 `WiredNativeEditorConfiguration` row with `box_name` set to the plugin name. `WiredConfigurationStore.Load` and `Save` stay as they are. They work for plugin boxes once `WiredNativeEditorProjection.Supports`, `Code`, `Metadata` and `TryCompile` know plugin names (section 9). The box keeps its row while the plugin is not loaded. A reset of the box through `WiredConfigurationStore.Reset` works the same way.

**Smallest change.**

- New: the four classes above, `IWiredTriStateCondition`, `WiredConditionResult`.
- `WiredBoxDescriptor`: add `string? PluginId { get; init; }`.
- `WiredComponent.Runtime.cs`: one branch at the top of `CreateConfiguredBox`.
- `WiredComponent` constructor: one more optional dependency, `IPluginHookGate`. Tests pass a fake.
- `WiredComponent.cs:107`: add `WiredPluginCondition` and `WiredPluginTrigger` to `PublicationEvaluationIsSilent`. They write nothing to the room while they are evaluated, so evaluating them must not seal the open publication. This is the "check for silent boxes" of spec section 16.1.

**Why `WiredModernBox`.** The engine sends every stack that holds an `IWiredConfiguredItem` through the runtime path (`WiredStackEngine.cs:347`). That path has the context, the captured settings per firing, the selection, the delays, the "else" actions and the flashes. The legacy path (`IWiredItem.Execute(params object[])`) has none of this.

## 3. Registry

**Decision.**

- `WiredBoxRegistry` keeps its frozen table of built-in boxes (`WiredBoxRegistry.cs:12`). It gets a second table, `ImmutableDictionary<string, WiredBoxDescriptor>`, for plugin entries. A write builds a new table and swaps it with `ImmutableInterlocked`, so readers never lock.
- New methods: `TryGetPlugin(string interactionName, out WiredBoxDescriptor)`, `AddPlugin(WiredBoxDescriptor)` and `RemovePlugin(string name)`.
- The plugin table is asked with the interaction name only. Built-in boxes keep their fallback to the item name (`ItemDefinition.cs:45-46`, `ItemDataManager.cs:168-169`). Plugin entries never use it.
- A name must start with `<plugin id>_` and must not be a built-in box name or a built-in interaction name (`InteractionTypes.GetTypeFromString` gives something other than `None`). The second rule matters because a plugin id such as `football` could otherwise register `football_gate`.
- A plugin entry may only be of category `Trigger`, `Action` or `Condition`.

**Where the kept record lives.** A new table, `plugin_registrations`:

| Column | Meaning |
|---|---|
| `name` (key) | Interaction name, for example `levels_teamteleport` |
| `plugin_id` | Owner |
| `kind` | `effect`, `condition`, `trigger`, `interaction` or `ball` |
| `editor_way` | 1 existing editor, 2 described form, 3 own client editor. Boxes only |
| `editor_code` | The code given to the box (section 9). Stable for the life of the row |
| `definition` | JSON: fields, context flags, trigger match rule, interaction steps, ball parameters |
| `first_seen`, `last_seen` | Times |

**Reason for a database table.** A stored box setting holds its editor code (`WiredNativeEditorConfiguration.NativeCode`), and `TryCompile` compares it (`WiredNativeEditorProjection.cs:569-570`). So a code must stay the same across restarts. The rows also describe the fields that check stored settings while the plugin is not loaded. The item rows and the box settings are in the database too, so they stay consistent in one backup.

**Boot order.** A new startable, `PluginRegistrationStore`, with `StartOrder` 5, reads the table and fills the registry. `ItemDataManager` starts at 10 (`ItemDataManager.cs:26`). So a definition with a plugin name gets the right `InteractionType` at boot, before any plugin process runs.

**At run time.** When a plugin registers, the emulator writes or updates the row, then adds the entry to the registry. When a plugin stops, the ledger removes only the binding. The descriptor and the row stay. The console command `plugins forget <id>` removes the rows of a plugin that the owner has uninstalled. A box whose entry is gone loads as an unknown box, as today.

## 4. Context

**Decision.** A box declares what it needs as flags. The box settings and the event basics are always sent, because they are small.

| Flag | Content | Where the proxy reads it | Cost |
|---|---|---|---|
| (always) Settings | Ints, text, picked furni ids, delay, sources | `context.ConfigurationOf(this)` | Already captured for the firing |
| (always) Event | Event kind, room id, chat text, team, value, plugin event name and key | `context.Event` | Fields of a record |
| `Actor` | The avatar of the event: avatar id, player id, name, x, y, z, rotation, team, effect, hand item, bot or player | `context.Event.Actor`, `RoomUser` fields | One object |
| `EventFurni` | The furni of the event: id, definition id, x, y, z, rotation, state, wall or floor | `context.Event.EventItem` | One object |
| `Selection` | The avatars and furni of the stack after selectors | `context.Selected` ids, then `context.UserIdentity` and `context.FurniIdentity` | Dictionary reads |
| `PickedFurni` | The box's own furni, resolved through its furni source, with position and state | `WiredModernBox.Furni(context, config, "items")` | The same resolve built-in boxes do |
| `AvatarsOnPicked` | Avatars on the tiles of the picked furni | `Item.GetAffectedTiles`, then `GameMap.GetRoomUsers(point)` (`GameMap.cs:401`) | One map read per tile |
| `AvatarsNearPicked` | The same, plus the 8 tiles around each picked furni | As above, with neighbours | Up to 9 reads per tile, tiles taken once |
| `Teams` | Game running or not, and per team: score and member avatar ids | `WiredGameState.GameRunning` (`WiredGameState.cs:29`), `GameManager.Points`, `RoomUser.Team` over `context.UserIdentity` | One pass over the room's avatars |
| `RoomAvatars` | All avatars in the room with position | `context.UserIdentity` | Largest flag; for chase and area logic |

**Which lock is held.** The proxy gathers the context inside the engine pass, so the engine lock (`WiredStackEngine._sync`, taken in `Pass`, `WiredStackEngine.cs:1054`) is always held. The room lock (`Room.NavigationSync`) is also held in a full room tick, a fast Wired pass, a wake pass, and in speech and furni clicks (they run through `Room.RunFastPass`, `WiredComponent.Runtime.cs:40-51`). A furni state change that runs at once from a packet thread (`WiredComponent.Dispatch` -> `DispatchStateChange`, `WiredComponent.cs:385-386`) holds only the engine lock. Built-in boxes read the room under the same locks, so the proxy adds no new race.

**Size of a hook message.** In a compact binary form: an avatar is about 32 bytes plus its name, a furni about 28 bytes plus its state text.

| Case | Size |
|---|---|
| Effect with actor, 5 picked furni, 6 ints, short text | about 0.4 KB |
| Collision box: 20 picked furni, avatars near picked tiles (10 avatars) | about 1.2 KB |
| Team teleport: teams with 16 players, 8 picked furni | about 1 KB |
| Worst case: 100 picks, 200 avatars in the room, 8 KB text | about 20 KB |

All of this is far below the message limit of 256 KB.

## 5. Action list

**Decision.** A hook answers with a list of actions from this closed list. The emulator checks each action, then applies it with the function the built-in box uses. An action may name only avatars and furni that are in the room now. In a Wired effect the check uses `context.UserIdentity`, `context.FurniIdentity` and `context.Targets`. A hook answer holds at most 256 actions.

| Action | Applied in a Wired effect by | Applied in a furniture interaction by |
|---|---|---|
| `Teleport(avatar, furni, fast)` | The teleport of `wf_act_teleport_to`: `WiredModernAction.Teleport` (`WiredModernAction.cs:1010`), with effect 4 or 235 and its tick timing | `GameMap.TeleportToItem` (`GameMap.cs:374`) |
| `MoveAvatar(avatar, x, y)` | `WiredRoomMovement.MoveAvatar` (`WiredRoomMovement.cs:574`), as `wf_act_move_rotate_user` does | `WiredRoomOperations.RelocateAvatar` (`WiredRoomOperations.cs:203`) |
| `SetState(furni, state)` | The state setter of `wf_act_toggle_state`: `LegacyDataString`, `WiredComponent.PublishState`, then a `StateChanged` event through `FurnitureStateEvents` (`WiredModernAction.cs:492-501`). Gates go through `GateTransitionService` | `LegacyDataString`, `Item.UpdateState()`, `FurnitureStateEvents`, as `InteractorGenericSwitch` does (`InteractorGenericSwitch.cs:116-132`) |
| `MoveFurni(furni, x, y, rotation?)` | `WiredRoomMovement.MoveFurniture` (`WiredRoomMovement.cs:143`) | `WiredRoomOperations.MoveItem` (`WiredRoomOperations.cs:167`) |
| `Effect(avatar, effectId)` | `RoomUser.ApplyEffect` (`RoomUser.cs:836`), as `wf_act_give_effect` does (`WiredOctoberActions.cs:96`) | The same |
| `HandItem(avatar, itemId)` | `RoomUser.CarryItem` (`RoomUser.cs:710`) | The same |
| `Whisper(avatar, text, style)` | The private branch of `wf_act_show_message`: `WiredChatComposer` through `WiredComponent.AfterFlash`, with `WiredChatRate` (`WiredModernAction.cs:883-920`) | `WiredChatComposer` sent to the client |
| `Say(avatar, text, style)` | The room branch of the same code, `Room.SendChat` | The same |
| `Alert(avatar, text)` | `GameClientExtensions.SendNotification` | The same |
| `JoinTeam(avatar, team)`, `LeaveTeam(avatar)` | `WiredGameState.Join` and `Leave` (`WiredGameState.cs:60`, `100`), as `wf_act_join_team` does, with its effect and `YouArePlayingGameComposer` | Not offered |
| `AddScore(team, points)` | `WiredGameState.GiveScore` (`WiredGameState.cs:32`), which calls `GameManager.AddPointToTeam` and raises the `Score` event | Not offered |
| `FireTrigger(name, avatar?, furni?, key)` | `WiredComponent.FirePluginTrigger` (section 7) | The same |
| `Collision(avatar, furni)` | `WiredComponent.Dispatch(new WiredRuntimeEvent(WiredEventKind.Collision) { Actor, EventItem })`, as `wf_act_chase` does (`WiredModernAction.cs:728`) | The same |

**Limits on values.** Text at most 400 characters, as the Show Message editor allows. A state text at most 64 characters. A tile must be valid on the map (`GameMap.ValidTile`). A team is 1 to 4. A plugin may only fire triggers of its own id.

**Smallest change.** `WiredModernAction.Teleport` and the body of the `wf_act_show_message` case are private today. Move both into internal static methods of a new class `WiredActionVerbs`, which `WiredModernAction` then calls. Behaviour does not change. The applier `WiredPluginActions` calls the same methods. All other functions in the table are public or internal already.

**Why the same functions.** The client must see the same packets in the same order as for a built-in box. A plugin furni move that is not in an open publication sends its own `WiredMovementBatchComposer` (`WiredRoomMovement.cs:325-331`), exactly as a built-in move does in that case. The first release does not let plugin moves join the shared publication of a firing (`WiredStackEngine.PublicationFor`, `WiredStackEngine.Publication.cs:30`). `PublicationFor` seals the open publication before a plugin effect runs, because a plugin effect is not a `WiredModernAction`.

**Return value.** The effect returns true when it applied at least one action. The "stop on success" add-on reads this value (`WiredStackEngine.cs:772`).

**Not in the first release.** Call stacks, send signal, variables, kick, mute, freeze, bot actions. They can be added later without a change of the hook shape.

## 6. The skipped result

**Decision.** A condition has three results.

```csharp
public enum WiredConditionResult { Failed, Passed, Skipped }

public interface IWiredTriStateCondition : IWiredContextualItem
{
    WiredConditionResult Evaluate(WiredRuntimeContext context);
}
```

`WiredPluginCondition` gives `Skipped` when the plugin is not running, does not answer in time, throws, or a budget is used up. All built-in conditions keep their `bool` and give only `Passed` or `Failed`.

**How it travels through the evaluation code** (`WiredStackEngine.Evaluation.cs`):

1. `EvaluateCondition` (line 671) changes its last parameter from `Action<bool> result` to `Action<WiredConditionResult> result`. It calls a new private `InvokeCondition(IWiredItem, WiredRuntimeContext)`. That wraps `InvokeRuntime` (`WiredStackEngine.Runtime.cs:784`) and maps `IWiredTriStateCondition.Evaluate`, or the `bool` of any other condition, to the new type.
2. For a plugin condition asked about many avatars (the `actors` loop, lines 679-701), `EvaluateCondition` sends one hook with all avatars and reads one answer per avatar. One avatar that passes is enough, as today. `Skipped` for the whole hook skips the stack.
3. `EvaluateFiring` (line 454) checks the result after each condition, in both loops (lines 517-528 and 535-546). On `Skipped` it sets `RuntimeFiring.Skipped = true` and ends with `yield break`, before `MatchConditions`.
4. Because it ends there, nothing after line 551 runs: no `ConditionsPassed`, no "else" actions (the `IsNegative` actions, lines 580-581), no negative signal, no flash of the trigger (line 585), no add-ons after conditions.
5. `RuntimeFiring` (line 707) gets a `Skipped` field. `AdvanceDispatchCore` already reads only `Accepted` and `ConditionsPassed`, which both stay false. So a skipped speech stack does not hide the chat, and a skipped click stack does not block the menu.

**Functions whose signatures change:** only `WiredStackEngine.EvaluateCondition`. New members: `InvokeCondition`, `RuntimeFiring.Skipped`, `IWiredTriStateCondition`, `WiredConditionResult`.

**Unchanged on purpose.** The legacy path in `RunStackCore` (`WiredStackEngine.cs:372-388`) never sees a plugin box, because a stack with a configured box goes to the runtime path. The condition modes of the evaluation add-ons ("any", "none" and so on) never see `Skipped`: the stack ends before they count. A built-in condition that runs out of the engine's execution budget still counts as failed, as today.

## 7. Triggers

**Decision.**

- A new member at the end of `WiredEventKind`: `Plugin` (`WiredRuntimeEvent.cs`).
- `WiredRuntimeEvent` gets `string PluginEvent { get; init; } = ""`. The existing `Code` field carries the key, and `Actor` and `EventItem` carry the avatar and furni.
- `WiredPluginTrigger.Events` is `[WiredEventKind.Plugin]`. Its `Execute(context)` is true when `context.Event.PluginEvent` equals its own name and the match rule holds. The match rule is data from the registration: "any", or "the key equals int setting N". There is no hook, because a hook in the dispatch path would make every event wait.
- A plugin trigger listens to its own named event only in the first release. It does not listen to core events.

**How a plugin fires it.**

- From queue code (a call): through the room inbox to `WiredComponent.FirePluginTrigger(name, avatar, furni, key)`.
- From a hook answer: the `FireTrigger` action calls the same method.
- `FirePluginTrigger` builds the event and calls `WiredComponent.Dispatch`. That goes to `_engine.Enqueue` (`WiredComponent.cs:427`), so the stacks run in the next pass of the room, like a click or a walk. The engine's depth limit (`TooDeep`, default 20) ends a loop of plugin triggers.

**How the path stays cheap.**

- `WiredComponent` keeps `Dictionary<string, int> _pluginTriggers`: the count of plugin trigger boxes per name in the room. `AddBox` and `TryRemove` (`WiredComponent.cs:1045`, `1056`) update it inside `_engine.Mutate`.
- `FirePluginTrigger` returns at once when the count for the name is 0. No event, no engine lock, no queue slot.
- Core events do not pay for plugin triggers beyond one type check each: `SnapshotDispatch` (`WiredStackEngine.Evaluation.cs:37-40`) already filters triggers by `Events.Contains(kind)`.

**Core collision.** A plugin raises the core collision trigger with the `Collision` action. It is the same event that `wf_act_chase` raises. Collision events run in the pass of the change (`RunsInPassOfChange`, `WiredStackEngine.Runtime.cs:120`), as for built-in boxes.

## 8. Where the hook waits

**Decision.** Every wait goes through one method: `PluginHookGate.TryInvoke(Room room, string name, HookRequest request, out HookAnswer answer)`. In this order it:

1. finds the live binding of the name. None: skip.
2. checks that the process is not marked silent (three timeouts in a row). Silent: skip.
3. checks the room budget: 4 ms of waiting per 50 ms window. The budget lives on `WiredComponent` and counts in the engine clock. Used up: skip.
4. checks the process budget: 20 ms per 50 ms window over all rooms. It lives on the plugin process object. Used up: skip.
5. sends the hook and waits at most the smallest of: the time limit (2 ms), what is left of the room budget, what is left of the process budget.
6. charges the time it waited to both budgets, and counts timeouts and skips for staff.

**Where each kind waits.**

| Kind | Called from | Thread | Locks held during the wait |
|---|---|---|---|
| Effect | `DrainDueActions` -> `Execute` -> `ExecuteRuntimeBody` (`WiredStackEngine.cs:656`, `931`; `WiredStackEngine.Runtime.cs:827`) | The thread of the pass in which the effect falls due (see the list below) | Engine lock, and room lock in room passes |
| Condition | `EvaluateFiring` steps, run by `AdvanceDispatch` | The thread of the pass that dispatches the event | Engine lock, and room lock in room passes |
| Trigger | No wait | - | - |
| Interaction: walk on, walk off | `LandingService` (`LandingService.cs:34`, `59`) in the full room tick | Thread pool, full room pass | Room lock |
| Interaction: use | `FurnitureUseService.Trigger` (`FurnitureUseService.cs:135`) | Packet thread | No room lock |
| Interaction: place, move | `RoomItemHandling.PlaceFloor` (`RoomItemHandling.cs:956-965`, `1165`) | Packet thread | The map lock is already released |

**The passes that run Wired, and their threads.**

| Pass | Started by | Thread |
|---|---|---|
| Full room tick, every 500 ms | `RoomManager.OnCycle` -> `RoomCycle.TryStart(full: true)` (`RoomManager.cs:72`, `103`) | Thread pool (`RoomCycle.cs:66`) |
| Fast Wired pass, every 50 ms for rooms with fast work | `RoomManager.cs:119` | Thread pool |
| Wake pass for a delayed effect between steps | `WiredComponent.StartWakePass` (`WiredComponent.cs:319`) | `WiredWakeWorkers.Shared` |
| Speech, furni click | `WiredComponent.Dispatch` -> `WithRoomOwner` -> `Room.RunFastPass` | Packet thread |
| Furni state change at once | `WiredComponent.Dispatch` -> `DispatchStateChange` | Packet thread |
| Ball flight step | `Soccer` schedule -> `Task.Run` -> `Room.RunFastPass` (`Soccer.cs:29`) | Thread pool. No hook runs here (section 10) |
| WIRED Link arrival | `WiredComponent.DispatchNow` | `WiredWakeWorkers.Shared` |

**Every place where a plugin wait can delay other rooms.**

1. **`WiredWakeWorkers.Shared`** (`WiredWakeWorkers.cs:26`). It has `max(2, cores / 2)` threads for all rooms. A wake pass that waits on a plugin holds one of them. On a small server two waiting rooms hold all of them, and every other room's delayed effects start late. This is the main reason for the process budget.
2. **The .NET thread pool.** Full room passes, fast passes, ball steps and packet handlers all run on it. Many rooms that wait at the same time hold many pool threads, and the pool adds new threads slowly.
3. **Packet threads.** A speech, click or state change that waits holds a pool thread and, for speech and clicks, the room lock. The room's own pass then waits for that lock on another pool thread.
4. **The engine lock of one room.** While a firing waits, other threads that enqueue events into the same room (walk, click, chat) wait for the engine lock. This stays inside the room.
5. **The process budget itself.** A slow plugin in one room uses up the shared budget, so the same plugin's hooks in other rooms are skipped. This changes what happens in other rooms, but it does not delay them.

The room tick is not at risk: with 4 ms per 50 ms, a 500 ms tick waits at most about 40 ms on plugins. A room is unloaded only after 30 missed ticks in a row (`RoomCycle.cs:9`).

The engine's own budget (`MaxExecutionsPerPass`, `WiredEngineLimits.cs:11`) counts box runs, not time. It stays as it is. The plugin budgets are separate and count time.

## 9. Editor data

**What the client needs for each way.**

| Way | Box registration | Code in the editor packet | What the client needs beforehand |
|---|---|---|---|
| 1. Existing editor | Names a built-in box of the same category, for example `wf_act_teleport_to` | The built-in box's code | Nothing |
| 2. Described form | A list of fields | A code from the plugin range | The editor list after login: code, plugin id, box name, the field list |
| 3. Own client editor | A list of fields (used by the server to check a save) and a component name | A code from the plugin range | The editor list after login: code, plugin id, box name, component name |

**Fields of a described form.** Each field maps onto one part of the stored box: an int slot (number, check box, choice list), the one text, the picked furni (with a largest count, and wall furni allowed or not), the user source, the furni source, the delay (effects only).

**Reserved code range.** For each of the three code spaces (trigger, action, condition): 20000 to 29999. Built-in codes use 0 to 64 and 9000 to 9001 (`UnreleasedHabboFeatures.cs:19-38`); add-on codes use 1000 to 2003 and are a separate space. The emulator gives the next free number when a box with way 2 or 3 registers for the first time, and stores it in `plugin_registrations`. A number is never given twice while its row exists.

**The editor list.** The emulator sends it after login, also when it is empty, with the list of active plugins (spec section 16). An entry: kind, code, plugin id, box name, way, fields or component name. Volt looks in the list when the editor packet holds a code it does not know.

**Where non-built-in boxes are rejected today, and the change.**

| Place | Today | Change |
|---|---|---|
| `WiredNativeEditorProjection.Supports` (line 22) | True only for built-in names | Also true for plugin entries |
| `WiredNativeEditorProjection.Code` (line 33) | Registry code or throws | Plugin entries give their stored code |
| `WiredNativeEditorProjection.CategoryMetadata` (line 123) | Throws for unknown names | Way 1: the metadata of the borrowed box. Ways 2 and 3: metadata built from the fields |
| `WiredNativeEditorProjection.TryCompile` (line 414; check at 569) | Fails when `Supports` is false or the code differs | A plugin branch before the built-in rules (below) |
| `WiredEditorSnapshot.Capture` (line 38) | Throws without a projection | Works once `TryProject` works |
| `WiredLegacyProtocol.Write` (line 164) | Throws without a projection | Works with the plugin code |
| `WiredConfigurationService.Save` (lines 62-67) | "This box has no supported native editor conversion" | Passes once `Supports` is true |
| `WiredConfigurationStore.Load` (lines 23, 45), `Save` (line 66), `DecodeRow` (line 55) | Need a built-in projection | Work through the plugin branch. `DecodeRow` also asks `TryGetPlugin` |
| `WiredModernBox.ApplyConfiguration` (line 29) | Needs `IsBound` when `Supports` is true | Works through the plugin branch |
| `InteractorWired.OnTrigger` (lines 41-45) | Refuses a box that is not configured | Proxy boxes are configured |
| `WiredComponent.LoadWiredBox` (line 490) | Null for an unknown descriptor | Gets the proxy from `CreateConfiguredBox` |

**The plugin branch of `TryCompile`.**

- Way 1: run the borrowed box's checks on the save, then bind the result to the plugin name. The plugin gets the owned ints as the editor sent them, not the order the built-in compile uses, so no hidden reordering reaches the plugin.
- Ways 2 and 3: the number of int slots equals the field list, each value is in its range, the text is within its length (or empty without a text field), the picks are within the picker's count, the sources are in the allowed lists, and the delay follows `WiredConfigurationLimits.IsEditorDelay`.
- A stored row of a plugin box is matched by name, not by code, so a change of editor way does not lose saved boxes. The compile writes the current code into the result.
- The result maps the fields onto `WiredConfiguration`: `IntParams`, `Text`, `SelectedItems`, `Delay`, `FurniSources["items"]`, `UserSources["users"]`.

## 10. Furniture interactions from plugins

**Lookup by name.** `ItemInteractorFactory.Create` (`ItemInteractorFactory.cs:20`) gets one check after the antenna check (line 38) and before the enum switch (line 42):

```csharp
if (PluginInteractions.TryGet(item.Definition.InteractionName, out var entry)) {
    return new InteractorPlugin(item, entry, gate);
}
```

`Item.Interactor` builds a new interactor on every read (`Item.cs:556`), so the lookup runs on every use. That matches spec section 12: an interaction is looked up by name each time it is used. Plugin Wired boxes stay with `InteractorWired` (line 34), because their furni opens the editor.

`InteractorPlugin` sends a hook only for the steps the plugin implements. The SDK runtime reports the implemented steps at registration.

**Missing call sites.**

| Step | Call site to add | Thread and lock |
|---|---|---|
| Walk off | `LandingService.LeaveOrigin`, before `item.UserWalksOffFurni(actor, false)` (`LandingService.cs:34`): `item.Interactor.OnWalkOff(actor)` | Full room pass, room lock |
| Walk on, walk off for Wired moves | `WiredComponent.DispatchWalkTransition` (`WiredComponent.cs:452-468`) today calls only `UserWalksOffFurni` and `UserWalksOnFurni`. Add the two interactor calls for plugin interactors only | Inside the Wired pass |
| Move | `RoomItemHandling.PlaceFloor`, next to `OnPlace` (`RoomItemHandling.cs:956-965`): when the item moved (`!newItem`), call `OnMove(session, from, to)` with the position `SetFloorItem` saved at its start (line 700) | Packet thread |

Two facts shape this:

- `OnPlace` runs today also when a player moves a furni (`item.Moving` is true, line 958), and never for a move without a player (Wired, rollers, balls). The design keeps this. `OnMove` is called only for a move by a player, so a roller does not send a hook on every step.
- The Wired walk transitions are limited to plugin interactors, so `InteractorSkateboard` and `InteractorFootballGate` keep their behaviour.

**Item definitions when a plugin adds a name while the server runs.** `InteractionType` is computed once, at load (`ItemDataManager.cs:88`). Many places read it: `Item.IsWired`, `GameMap.AddSpecialItems`, `LayeringEligibility`, `RoomItemSnapshot`. Placed items hold their `ItemDefinition` object (`Item.cs:64`). So:

1. `ItemDataManager.ReadInteractionType` (line 158) asks the plugin tables first, by interaction name: a plugin box gives `WiredEffect`, `WiredCondition` or `WiredTrigger`, and a plugin ball gives `Football`.
2. A new method `ItemDataManager.RefreshInteractions(IReadOnlyCollection<string> names)` sets `InteractionType` again on each definition with one of these names. It changes the existing objects, so placed items see the new value.
3. After that, each loaded room runs, in its own pass (`Room.RunFastPass`): for each floor item with one of the names, `GetWired().LoadWiredBox(item)` for a box that is not in the engine yet, and `GameMap.AddSpecialItems(item)` for a ball.
4. `:update furni` builds new definition objects (`ItemDataManager.cs:140-141`) that placed items do not see. The refresh therefore also walks the placed items of loaded rooms and updates their `Definition` objects.

The refresh runs only for names that are new to the registration table. After a restart every known name is in place before the definitions load (section 3).

**A ball that a plugin provides or tunes.**

- A plugin registers a ball name with `BallParameters`. The definition gets `InteractionType.Football`, so `GameMap.AddSpecialItems` (`GameMap.cs:964`), its removal (line 1001) and `LayeringEligibility` (line 13) work without change.
- `Soccer.AddBall` stores the parameters per ball: the plugin's for a plugin name, `BallParameters.Default` otherwise. `Default` holds today's numbers, so the built-in ball does not change. A plugin can tune only its own ball names.
- The parameters replace these fixed values in `Soccer.cs`:

| Parameter | Today |
|---|---|
| `KickPower` | 6, or 9 for `es_puck` furni (line 117) |
| `DribblePower` | 1 (lines 83, 109) |
| `StepMilliseconds` | 500, divided by the speed digit (line 179) |
| `States` | The speed digit times 11, "55" down to "11" (line 196) |
| `AvatarPass`, `AvatarStop`, `AvatarBounce` | One third each (line 145) |
| `MaxTurns` | 2 turns at a blocked tile per step (line 138) |
| `GoalFlashMilliseconds` | 2000 (line 13) |

- No hook runs in the flight loop. A flight step runs every 60 to 500 ms per ball, and a wait there would cost the room budget at once. A goal is sent to the plugin as an after-event, not a hook.
- `Soccer.Score` (line 243) raises the football counters directly and does not call `GameManager.AddPointToTeam`. So a goal does not raise the Wired `Score` event today. This note does not change it.

## 11. The SDK shape

All types are in `Plus.Plugin.Sdk`. None refers to an emulator type. The listings show signatures; method bodies are left out.

```csharp
namespace Plus.Plugin.Sdk.Wired;

// Ids are typed so an avatar id cannot be passed where a furni id belongs.
public readonly record struct AvatarId(int Value);
public readonly record struct PlayerId(int Value);
public readonly record struct FurniId(uint Value);

public enum Team { None, Red, Green, Blue, Yellow }

[Flags]
public enum HookContext
{
    None = 0,
    Actor = 1,
    EventFurni = 2,
    Selection = 4,
    PickedFurni = 8,
    AvatarsOnPicked = 16,
    AvatarsNearPicked = 32,
    Teams = 64,
    RoomAvatars = 128
}

[AttributeUsage(AttributeTargets.Class)]
public sealed class WiredEffectAttribute(string name) : Attribute
{
    public string Name { get; } = name;
    public HookContext Needs { get; init; }
    public bool Else { get; init; }               // Runs when the conditions fail.
}

[AttributeUsage(AttributeTargets.Class)]
public sealed class WiredConditionAttribute(string name) : Attribute
{
    public string Name { get; } = name;
    public HookContext Needs { get; init; }
}

[AttributeUsage(AttributeTargets.Class)]
public sealed class WiredTriggerAttribute(string name) : Attribute
{
    public string Name { get; } = name;
    public int MatchIntSlot { get; init; } = -1;  // -1: any key. Otherwise the key must equal this int setting.
}

public interface IWiredBox
{
    WiredEditor Editor => WiredEditor.Form();
}

public interface IWiredEffect : IWiredBox
{
    void Run(WiredHook hook, Actions actions);
}

public interface IWiredCondition : IWiredBox
{
    bool Check(WiredHook hook);
}

public interface IWiredTrigger : IWiredBox { }

public abstract record WiredEditor
{
    public static WiredEditor Existing(string builtInBox) => new ExistingEditor(builtInBox);
    public static WiredEditor Form(params WiredField[] fields) => new FormEditor(fields);
    public static WiredEditor Client(string component, params WiredField[] fields) => new ClientEditor(component, fields);
}

public sealed record ExistingEditor(string BuiltInBox) : WiredEditor;
public sealed record FormEditor(IReadOnlyList<WiredField> Fields) : WiredEditor;
public sealed record ClientEditor(string Component, IReadOnlyList<WiredField> Fields) : WiredEditor;

public abstract record WiredField(string Label);
public sealed record NumberField(string Label, int Slot, int Min, int Max, int Default) : WiredField(Label);
public sealed record CheckField(string Label, int Slot, bool Default) : WiredField(Label);
public sealed record ChoiceField(string Label, int Slot, IReadOnlyList<string> Options, int Default) : WiredField(Label);
public sealed record TextField(string Label, int MaxLength) : WiredField(Label);
public sealed record FurniPicker(string Label, int Max, bool Wall = false) : WiredField(Label);
public sealed record UserSourceField(string Label) : WiredField(Label);
public sealed record FurniSourceField(string Label) : WiredField(Label);
public sealed record DelayField(string Label) : WiredField(Label);

public sealed record WiredSettings(IReadOnlyList<int> Ints, string Text, IReadOnlyList<FurniId> Furni, int DelayMilliseconds);

public sealed record AvatarInfo(AvatarId Id, PlayerId? Player, string Name, int X, int Y, double Z, int Rotation,
    Team Team, int Effect, int HandItem, bool IsBot);

public sealed record FurniInfo(FurniId Id, int DefinitionId, int X, int Y, double Z, int Rotation, string State, bool Wall);

public sealed record TeamInfo(Team Team, int Score, IReadOnlyList<AvatarId> Members);

public sealed record WiredHook(
    int RoomId,
    WiredSettings Settings,
    WiredEventInfo Event,
    AvatarInfo? Actor,
    FurniInfo? EventFurni,
    IReadOnlyList<AvatarId> SelectedAvatars,
    IReadOnlyList<FurniId> SelectedFurni,
    IReadOnlyList<FurniInfo> PickedFurni,
    IReadOnlyList<AvatarInfo> Avatars,
    bool GameRunning,
    IReadOnlyList<TeamInfo> Teams);

public sealed record WiredEventInfo(string Kind, string Text, Team Team, long Value, string PluginEvent, int Key);

public sealed class Actions
{
    public void Teleport(AvatarId avatar, FurniId furni, bool fast = false);
    public void MoveAvatar(AvatarId avatar, int x, int y);
    public void SetState(FurniId furni, string state);
    public void MoveFurni(FurniId furni, int x, int y, int? rotation = null);
    public void Effect(AvatarId avatar, int effectId);
    public void HandItem(AvatarId avatar, int handItemId);
    public void Whisper(AvatarId avatar, string text, int style = 0);
    public void Say(AvatarId avatar, string text, int style = 0);
    public void Alert(AvatarId avatar, string text);
    public void JoinTeam(AvatarId avatar, Team team);
    public void LeaveTeam(AvatarId avatar);
    public void AddScore(Team team, int points);
    public void FireTrigger<TTrigger>(AvatarId? avatar = null, FurniId? furni = null, int key = 0) where TTrigger : IWiredTrigger;
    public void Collision(AvatarId avatar, FurniId furni);
}
```

Furniture interactions and balls:

```csharp
namespace Plus.Plugin.Sdk.Furniture;

[AttributeUsage(AttributeTargets.Class)]
public sealed class FurniInteractionAttribute(string name) : Attribute
{
    public string Name { get; } = name;
    public HookContext Needs { get; init; }
}

// Only the steps a class implements are registered, so the emulator sends no hook for the others.
public interface IFurniInteraction
{
    void OnUse(FurniUse use, Actions actions) { }
    void OnWalkOn(FurniStep step, Actions actions) { }
    void OnWalkOff(FurniStep step, Actions actions) { }
    void OnPlace(FurniPlaced placed, Actions actions) { }
    void OnMove(FurniMoved moved, Actions actions) { }
}

public sealed record FurniUse(int RoomId, FurniInfo Furni, AvatarInfo Avatar, int Request, bool HasRights);
public sealed record FurniStep(int RoomId, FurniInfo Furni, AvatarInfo Avatar);
public sealed record FurniPlaced(int RoomId, FurniInfo Furni, PlayerId Player);
public sealed record FurniMoved(int RoomId, FurniInfo Furni, int FromX, int FromY, int FromRotation, PlayerId Player);

[AttributeUsage(AttributeTargets.Class)]
public sealed class FurniBallAttribute(string name) : Attribute
{
    public string Name { get; } = name;
}

public interface IFurniBall
{
    BallParameters Parameters { get; }
}

public sealed record BallParameters
{
    public int KickPower { get; init; } = 6;
    public int DribblePower { get; init; } = 1;
    public int StepMilliseconds { get; init; } = 500;
    public IReadOnlyList<string>? States { get; init; }   // Index = speed. Null: speed digit times 11.
    public int AvatarPass { get; init; } = 1;
    public int AvatarStop { get; init; } = 1;
    public int AvatarBounce { get; init; } = 1;
    public int MaxTurns { get; init; } = 2;
    public int GoalFlashMilliseconds { get; init; } = 2000;
}
```

Rules that follow from the design:

- `Run`, `Check`, and the interaction steps run on a hook thread of the plugin process. They are synchronous and cannot make calls.
- A condition that throws is skipped. An effect that throws does nothing.
- For a condition asked about many avatars, the SDK runtime calls `Check` once per avatar, with `Actor` set to that avatar, and sends all answers in one reply.
- Queue code fires a trigger with a call, for example `rooms.FireWiredTrigger<LevelUp>(roomId, avatar)`. It goes through the room inbox.

## 12. Risks and open questions

Each point can only be settled with code. The experiment says how.

1. **Wake workers under plugin waits.** Does a slow plugin delay delayed effects in other rooms on a server with one or two cores? Experiment: 16 rooms, each with a stack that has a delayed plugin effect, against a plugin that sleeps 3 ms. Measure how late built-in delayed effects in a 17th room land, with 2 and with 4 workers. If they land late, give plugin waits their own small worker set, or raise the worker count while a plugin with Wired boxes is active.
2. **Thread pool starvation.** Do many rooms that wait at the same time slow down packet handling? Experiment: 50 rooms with plugin conditions on a repeat trigger, plugin answers after 1.5 ms. Measure the delay of a walk packet and the start time of room ticks.
3. **The 2 ms wait on one core.** Can a game thread wait 2 ms and get the answer, when the plugin process shares the only core? Experiment: the phase 0 channel spike with one core, a pinned emulator and a pinned plugin process.
4. **Waiting under the engine lock.** Other threads that enqueue events into the room block during the wait. Experiment: one room, many clicks per second, plugin conditions of 1.5 ms. Measure click answer times against the same room without plugin boxes.
5. **Field changes of a loaded box.** When a new plugin version changes the field list, a loaded box may hold settings that no longer compile, and `WiredModernBox.ApplyConfiguration` would throw. Experiment: load a room, change a field range, reload the plugin, open and save the box, and reload the room. Decide between "keep the old fields until the room loads again" and "reset settings that no longer fit".
6. **Way 1 and the built-in compile.** Some built-in compiles reorder or normalize ints (for example `wf_trg_says_something`). Experiment: register a plugin box for each borrowable built-in editor, save it from Volt, and compare what the plugin receives with what the editor sent. Make a list of editors that can be borrowed.
7. **A new `WiredEventKind` member.** Some code may switch on the enum without a default branch, or store it as a number. Experiment: add `Plugin`, build, and run the Wired tests in `Plus.Tests`.
8. **Plugin effects and the shared publication.** A plugin furni move sends its own movement packet, so it may look different from a built-in move in the same firing. Experiment: one stack with a built-in Move and Rotate and a plugin `MoveFurni` on the same tick. Compare the packets the client gets with two built-in moves.
9. **Walk events for Wired moves.** Should built-in interactors also get walk-on and walk-off for Wired teleports and slides? Experiment: a Wired teleport onto a skateboard rail and onto a football gate, with and without the extra calls, compared with official behaviour.
10. **Refresh while rooms run.** Is it safe to change `InteractionType` on a shared definition while room passes read it? Experiment: register a plugin box name while 20 rooms with that furni run their ticks, and check that every box loads once and no pass throws.
11. **The ball parameters.** Do the parameters cover the reference ball? Experiment: build the custom ball of the reference set with `BallParameters` only, and list what it cannot do (for example its own rule for a valid move).
12. **Size of `RoomAvatars`.** A box with this flag in a full room on a fast repeat trigger may send much data. Experiment: a 200-avatar room with a 50 ms repeat stack using the flag. Measure bytes per second and time to gather. If too high, cap the list or refuse the flag on repeat triggers.
13. **Team data source.** Wired teams, Battle Banzai teams and Freeze teams are kept in different places (`WiredGameState`, `TeamManager`). Experiment: set up all three kinds of team in one room and check that the `Teams` context shows the same members as the built-in team conditions.

**Answers that the code gives.**

- **5. Field changes of a loaded box.** Both choices, each where it is safe. A loaded box keeps the fields it was made with until its room loads again, so its settings stay bound and its editor still opens. When a box loads, a stored row that no longer fits the fields is fitted: a value outside its field takes the field's default, a missing slot gets its default, extra ints, a text that is too long and picks without a picker are cut. The row in the database stays as it was until the owner saves the box.
- **6. Borrowable editors.** A plugin box can borrow the editor of a built-in box of the same kind that has a native editor, no variables, no hidden state and a default that saves as it is. Not borrowable: the snapshot boxes (`wf_act_match_to_sshot`, `wf_cnd_match_snapshot`, `wf_cnd_not_match_snap`, `wf_trg_stuff_state`), `wf_act_move_rotate` (a frame int of the hotel), the signal and group move boxes with a second pick list (`wf_act_send_signal`, `wf_act_neg_send_signal`, `wf_trg_recv_signal`, `wf_act_move_furni_as_group`), the chest and transaction boxes, and the variable boxes. `WiredPluginEditor.Borrowable` gives the list, and a test checks for each one that the plugin gets the ints as the editor sent them.
- **7. A new `WiredEventKind` member.** `Plugin` is the last member, so no other member changed its number. Every switch over the enum has a default branch, and no built-in trigger lists `Plugin`. The Wired tests pass unchanged.
- **8. Plugin effects and the shared publication.** A plugin `MoveFurni` keeps its own movement packet. The engine seals the open publication before a plugin effect runs, so a built-in move before it and the plugin move go out as two packets in the same pass, and a built-in move after it starts a new one. All of them land in the same room tick. The packets the client gets were not compared with a client: joining the shared publication stays a later change, and it does not change the hook or the action list.
- **9. Walk events for Wired moves.** Only plugin interactions get the walk-on and walk-off steps of a Wired move (`WiredComponent.DispatchWalkTransition`). The hotel's own interactions, the skateboard rail and the football gate included, keep their behaviour, so a hotel without plugins does not change. The walk-off step of a normal walk (`LandingService.LeaveOrigin`) is also called for plugin interactions only, because no interaction of the hotel has a walk-off step.
- **10. Refresh while rooms run.** `ItemDataManager.RefreshInteractions` sets the type on the shared definitions and on the definitions of placed furni in loaded rooms. `WiredComponent.LoadPluginBoxes` loads the new boxes under the engine lock and skips a box that the engine holds, so each box loads once, also when several threads refresh at the same time. A pass that reads the old type sees an ordinary furni until then.
- **11. The ball parameters.** The custom ball of the examples (`examples/plugins/CustomBall`) is built with `BallParameters` only: kick and dribble power, step time, states, the weights at an avatar, the turns at a blocked tile and the goal flash. The numbers cannot express: a rule of its own for which tile is free (for example to roll over some furni or to stop at others), a goal of its own kind or a goal that counts for something other than the football counters, a kick power that depends on the walk (a run-up) or on the player, a slowdown that is not one step of power per move, a curve, and a reaction to bots and pets (a bot never kicks). These need code in the emulator. A goal reaches plugins as the event `BallScored` after it happened.
- **Can break a hotel.** Points 1, 2 and 4 are not measured: a slow plugin can delay delayed effects in other rooms on a server with few cores, and waiting under the engine lock slows clicks in the same room. The budgets bound it, but the numbers are not proven. Point 12 can send much data from a full room on a fast repeat stack.

## 13. How the code settled it

Where the built code differs from the sections above, the code and this section are right.

- **Proxy boxes.** `WiredPluginEffect`, `WiredPluginCondition` and `WiredPluginTrigger` are internal classes in `HabboHotel/Items/Wired/Plugins/`. The descriptor holds the whole box definition (`WiredBoxDescriptor.Plugin`, a `WiredPluginDefinition`), and `PluginId` reads it. A box keeps the definition it was made with until its room loads again.
- **The gate.** The gate is not a constructor argument of `WiredComponent`, because its types are internal. `WiredComponent.PluginGate` is an internal property. Without a value set by a test it is `GamePlugins.WiredGate`, which `PluginService` sets when the plugin system is on. `PluginHookGate` talks to the plugin manager through `IWiredPluginLayer`.
- **Room budget.** The room budget is the room window of `HookBudgets` that chat and walk hooks use too. So all waiting on plugins in one room shares one budget, as spec section 9 says. A Wired question uses `HookScope.Room` and so is charged to the room and to the plugin process, never to a player.
- **Registration.** A plugin sends its boxes with the call `CallKind.WiredRegister` while it starts. The answer has one outcome per box, with the editor code as its value. A box name has 1 to 64 lower-case letters, digits and underscores, so migration 182 widens `furniture.interaction_type` to 64 characters. A box keeps its kind for the life of its row. `InteractionTypes.GetTypeFromString` knows plugin boxes too.
- **Codes.** A code from the plugin range is given when a box first registers with a form or a client editor, and it stays in the row also when the box later uses a borrowed editor. The next free code is counted per kind from the rows.
- **`plugins forget <id>`** is a console command. It refuses while the plugin runs.
- **Context.** The actor of an effect and of a condition is the actor of the event. A box with an avatar source field gets the avatars of the chosen source instead, and the plugin process runs an effect once per avatar, as it checks a condition. `AvatarsOnPicked` and `AvatarsNearPicked` read every tile of each picked furni, its own tile included. The kind of event goes to the plugin as a fixed name from `WiredEventKinds`. `Teams` lists teams 1 to 4 with the score of `GameManager.Points` and the avatars whose `RoomUser.Team` is that team. A furni or a pick whose id does not fit an `int` is left out.
- **Actions.** `WiredActionVerbs` holds the teleport, the message, the state write and the team join and leave of the built-in boxes. `SetState` goes through `GateTransitionService` in a room with sequenced gates. `Whisper` and `Say` use the bubble of a Show Message box that was never saved (style 202). `Alert` reaches players only. `Effect` and `HandItem` take 0 to 99,999, `AddScore` -1000 to 1000 and not 0, `MoveFurni` a rotation of 0 to 7 or none. A teleport or a furni move names a floor furni.
- **Several avatars.** For the `actors` loop, `WiredPluginCondition.EvaluateAny` sends one question with all avatars, and the plugin process calls `Check` once per avatar.
- **Triggers from queue code.** The call `CallKind.WiredFireTrigger` fires a trigger of the calling plugin in a loaded room. The SDK side of it waits for `IRooms`.
- **Editor list.** The list goes to Volt as the message `volt.wired` (see `client-messages.md`). Boxes with a borrowed editor are not in it.
- **Furni interactions.** `ItemInteractorFactory` asks the furni table of plugins (`PluginFurni`) by interaction name after the antenna check. `InteractorPlugin` sends the hook `FurniInteraction` only for the steps the plugin class implements itself; the plugin process finds them from the interface map of the class. A step that the plugin does not implement, or that comes while the plugin is not running, goes to the plain interaction of the furni (the generic switch), so the furni is a plain furni and loses nothing. A plugin that runs but does not answer in time changes nothing. A question about a player's step is charged to the room and to the player.
- **Steps and call sites.** `OnMove` has a new signature, `OnMove(session, item, fromX, fromY, fromRotation)`, because a move step needs the old rotation. `RoomItemHandling.PlaceFloor` calls it after `OnPlace` for a move by a player that changed the place; `OnPlace` of a plugin interaction ignores a move. `LandingService.LeaveOrigin` and `WiredComponent.DispatchWalkTransition` call the walk steps for plugin interactions only. `HookContext` on `[FurniInteraction]` has no effect yet: the step records carry the furni and the avatar.
- **Interaction actions.** An interaction answers with the actions of section 5, applied by `PluginFurniActions` as the table says. `JoinTeam`, `LeaveTeam` and `AddScore` are not applied. `Whisper` and `Say` use the bubble of a Show Message box that was never saved and have no rate limit of their own, because a player's action starts each step. `FireTrigger` fires only triggers of the same plugin.
- **Balls.** A ball row of `plugin_registrations` (kind `ball`) keeps the numbers as JSON. `BallParameters.For` reads the numbers on each move, so new numbers after a setting change (the call `BallTune`) apply at once. A ball keeps its last numbers while its plugin is off. After `plugins forget` a ball moves with the hotel's numbers until the next start, then it is a plain furni.
- **Furniture rows.** `[FurniDefinition]` rows go into the table `furniture` (`PluginFurnitureRows`) while the plugin starts, when no furni has that item name; a row of the hotel is never changed. A new row gets the next free sprite id of its kind from 900,000,000 up, so a furni that the owner imports later cannot get the same id, and the interaction name of its class. A wall row is taken only for a furni interaction, because a Wired box and a ball are floor furni. The row joins the loaded definitions at once (`ItemDataManager.Add`). The row survives a restart in `furniture`; its interaction name finds the kept registration, which loads before the definitions. Adding a row is written to the audit log.
- **Rooms API.** `IRooms` and `IFurniDirectory` are calls 200 to 209 (`PluginManager.Rooms.cs`, `HotelPluginEnvironment.Rooms.cs`). Each uses the hotel service that does the same thing for a player: `IRoomDataLoader` for `FindAsync`, `RoomItemPlacementService` and `RoomItemPickupService` for the batches, `RoomCreationService` and `RoomManager.CreateRoom` for `CreateAsync`, `Habbo.GoToRoom` (also used by the staff summon) for `SendPlayerAsync`, and the item definitions for the directory. Room copy (`RoomCopyService`) and owner change (`RoomOwnerService`) are new hotel services, because the hotel had none. A batch has 1 to 100 furni, the player must be online and in the room, and each furni runs on its own pass of the room. The plugin hooks `FurniPlacing` and `FurniMoving` are not asked, and furni events are not sent, for a plugin's own batch. A failure reads `index: reason`. A snapshot holds at most 1 MB. `FireTriggerAsync` uses the call `WiredFireTrigger` of part 1.
- **SDK.** The SDK in `Plus.Plugin.Sdk/Wired.cs` did not change for this part. It uses the names of that file, not the listing in section 11: `RoomActions`, `FurniPickerField`, `AvatarSourceField`, `TeamField`, `WiredTriggerAttribute.MatchSlot`, `Tile`, `FurniPlacement`, `FurniMove`. The furniture part added one event, `BallScored`.
