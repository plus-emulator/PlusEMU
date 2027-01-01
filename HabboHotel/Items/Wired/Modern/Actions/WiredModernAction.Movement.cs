using Plus.HabboHotel.Items.Wired.Configuration;
using Plus.HabboHotel.Items.Wired.Runtime;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.PathFinding;

namespace Plus.HabboHotel.Items.Wired.Modern.Actions;

public sealed partial class WiredModernAction
{
    private bool ExecuteMovement(string name, WiredRuntimeContext context, WiredConfiguration config)
    {
        var movers = config.FurniSources.ContainsKey("movers")
            ? Furni(context, config, "movers") : [];

        if (name is not ("wf_act_match_to_sshot" or "wf_act_set_altitude" or "wf_act_toggle_state" or "wf_act_toggle_to_rnd")) {
            movers = movers.Where(item => item.IsFloorItem).ToArray();
        }

        var flashedBox = false;
        var queuedBlob = false;
        var startedCounter = false;

        if (name == "wf_act_toggle_state") {
            // A game up counter starts counting and keeps counting; a later firing neither restarts nor stops it.
            foreach (var counter in movers.Where(WiredToggleStateTargets.IsStartedByToggle)) {
                if (!_clocks.IsRunning(counter)) {
                    startedCounter |= _clocks.Control(counter, 0, context.NowMilliseconds, WiredClockOrigin.ModernWired, context.Event.Actor);
                }
            }

            movers = [.. movers.Where(item => !WiredToggleStateTargets.IsStartedByToggle(item))];

            // A box of the stack that is running has flashed already, and the toggle flips it again, so it ends in the toggled state.
            var own = context.CapturedStack.Select(x => x.Item.Id).ToHashSet();
            movers = WiredToggleStateTargets.Resolve(movers, box => context.Room.GetWired().Flash(box, own.Contains(box.Id)),
                item => context.Room.GetWired().TryQueueBatchData(item), out flashedBox);

            // A blob changes on the next room tick, not in this batch.
            var deferred = WiredDeferredStates.For(context.Room);

            foreach (var blob in movers.Where(WiredDeferredStates.IsBlob).ToArray()) {
                deferred.ToggleOnNextRoomTick(blob);
                queuedBlob = true;
            }

            movers = [.. movers.Where(item => !WiredDeferredStates.IsBlob(item))];

            if (movers.Any(item => !WiredToggleStateTargets.WritesOnlyBatchData(item))) {
                context.Publication?.Flush();
            }
        }

        if (name == "wf_act_toggle_to_rnd") {
            movers = WiredToggleStateTargets.ResolveRandom(movers);
        }

        var passengers = WiredRoomMovement.CapturePassengers(context, movers);

        var targets = config.FurniSources.ContainsKey("targets") ? Furni(context, config, "targets", name == "wf_act_furni_to_furni"
            || name == "wf_act_move_furni_to" && config.IntParams.Length == 4
            || name == "wf_act_move_furni_as_group" && config.IntParams.Length == 6) : [];

        if (name is "wf_act_move_furni_as_group" or "wf_act_teleport_to" && config.Origin?.Native != null) {
            targets = targets.Where(item => item.IsFloorItem).ToArray();
        }

        // Furni To Furni with a wall item as its only target moves nothing.
        if (name == "wf_act_furni_to_furni") {
            targets = targets.Where(item => item.IsFloorItem).ToArray();
        }

        var movementUsers = config.UserSources.ContainsKey("users") ? Users(context, config, "users") : [];
        // Furniture sent to a user lands on that user's own tile, whichever selected user was picked; no other occupant is let through.
        IReadOnlySet<int>? landingUsers = name == "wf_act_furni_to_user" && movementUsers.Length > 0
            ? movementUsers.Select(user => user.VirtualId).ToHashSet() : null;

        var movedAny = new WiredMovementActions(_random).Execute(name, config, movers, targets, movementUsers,
            (item, x, y, rotation, height) => _movement.MoveFurniture(context, item, x, y, rotation, height,
                WiredMovementActions.Steps.Contains(name)
                && !(name == "wf_act_move_furni_to" && config.IntParams.Length == 4
                    || name == "wf_act_move_furni_as_group" && config.IntParams.Length == 6), passengers: passengers,
                landingUsers: landingUsers),
            (user, target, slide, fast, walkMode) => slide
                ? _movement.MoveAvatar(context, user, target.GetX, target.GetY, true, walkMode)
                : Teleport(context, user, target, fast),
            (item, state) => WiredActionVerbs.SetState(context, item, state, _publish),
            // v2 only: state toggles and snapshot restores go through the per-gate sequencer.
            GateTransitionService.For(Instance) == null ? null : (item, nextState) => GateTransitionService.ToggleState(item, nextState, GateCloseReason.Wired,
                afterWrite: _ =>
                {
                    // A queued write can land after the triggering user left: the change is still reported.
                    if (FurnitureStateEvents.TakeFollowedWrite(item)) {
                        _publish(new(WiredEventKind.StateChanged) { Actor = FurnitureStateEvents.Present(context.Room, context.Event.Actor), EventItem = item });
                    }
                }) is GateTransition.Applied or GateTransition.Queued,
            // A Move/Rotate step onto a stackable block lands on top of it (z 1.0), also when that block arrived in the same firing;
            // only furniture that cannot be stacked on blocks it.
            (movers, step) => _movement.MoveTogether(context, movers, step, passengers, WiredMovementActions.Steps.Contains(name),
                stackableBlocks: name != "wf_act_move_rotate", randomStacks: name == "wf_act_move_rotate"), context.Room.GetGameMap().ValidTile,
            (item, snapshot, position, altitude) => _movement.RestoreWallSnapshot(context, item, snapshot, position, altitude),
            (item, operation, altitude) => _movement.SetWallAltitude(context, item, operation, altitude));

        // A group's moves are listed in pick order, though the landings are worked out leading edge first so members do not stack on each other.
        if (name == "wf_act_move_furni_as_group" && config.IntParams.Length == 6) {
            context.Publication?.Reorder(movers);
        }

        if (name == "wf_act_toggle_state") {
            foreach (var button in movers.Where(WiredDeferredStates.IsButton)) {
                if (button.LegacyDataString == "1") {
                    WiredDeferredStates.For(context.Room).ResetAfterDelay(button, context.NowMilliseconds);
                }
                else {
                    WiredDeferredStates.For(context.Room).CancelReset(button);
                }
            }
        }

        return movedAny || flashedBox || queuedBlob || startedCounter;
    }

    private bool ChaseOrFlee(string name, WiredRuntimeContext context, Item[] items)
    {
        var carry = WiredRoomMovement.CapturePassengers(context, items);
        var changed = false;
        _directions.Retain(context.Targets.AllFurni());

        foreach (var item in items) {
            changed |= MoveItem(item);
        }

        return changed;

        bool MoveItem(Item item)
        {
            bool Move(int x, int y) => _movement.MoveFurniture(context, item, x, y, item.Rotation, null, passengers: carry);
            var flee = name == "wf_act_flee";
            // Flee moves with any user in the room. Chase only follows a user in its own row or column; at other offsets it takes a
            // random step. Flee steps straight away only from such a user, too.
            // Chase also needs a clear line to the user. The line is clear when the mover could move onto every tile in between.
            // Chase ignores a user who stands on the mover.
            var random = _random ?? Random.Shared;
            var lined = context.Targets.AllUsers().Where(user => (user.X == item.GetX || user.Y == item.GetY)
                && (flee || !WiredRoomOperations.IsOnItem(user, item)));
            var oneTile = item.Definition.Width == 1 && item.Definition.Length == 1;
            var inLine = WiredDirectionalActions.Nearest(item, flee || !oneTile ? lined : lined.Where(ClearLine), 3, random);
            var nearest = flee ? WiredDirectionalActions.Nearest(item, context.Targets.AllUsers(), null, random) : inLine;

            if (nearest == null) {
                if (flee) {
                    return false;
                }

                // A blocked random direction is retried. The random step never goes straight back.
                int[] headings = [0, 2, 4, 6];
                Random.Shared.Shuffle(headings);
                var back = _directions.LastChaseStep(item) is { } last ? (last + 4) % 8 : -1;

                foreach (var heading in headings.OrderBy(heading => heading == back)) {
                    var step = Rotation.Offset(heading);

                    if (Move(item.GetX + step.X, item.GetY + step.Y)) {
                        _directions.RememberChaseStep(item, heading);

                        return true;
                    }
                }

                return false;
            }

            if (Math.Abs(nearest.X - item.GetX) + Math.Abs(nearest.Y - item.GetY) <= 1) {
                _publish(new(WiredEventKind.Collision) { Actor = nearest, EventItem = item });

                return true;
            }

            var candidates = flee ? WiredDirectionalActions.FleeSteps(item, inLine, nearest).ToArray()
                : WiredDirectionalActions.Steps(item, nearest, false).Take(1).ToArray();
            var (fromX, fromY) = (item.GetX, item.GetY);

            foreach (var candidate in candidates) {
                if (Move(candidate.X, candidate.Y)) {
                    if (!flee) {
                        _directions.RememberChaseStep(item, Enumerable.Range(0, 4).Select(index => index * 2)
                            .First(heading => Rotation.Offset(heading) == new System.Drawing.Point(candidate.X - fromX, candidate.Y - fromY)));
                    }

                    return true;
                }
            }

            return false;

            bool ClearLine(RoomUser user)
            {
                var (dx, dy) = (Math.Sign(user.X - item.GetX), Math.Sign(user.Y - item.GetY));
                var collision = WiredRoomMovement.Collision(context.Policy.Addons.Physics, step: false);

                for (var (x, y) = (item.GetX + dx, item.GetY + dy); (x, y) != (user.X, user.Y); (x, y) = (x + dx, y + dy)) {
                    if (!WiredRoomOperations.CanMoveItem(context.Room, item, x, y, item.Rotation, throughUsers: true, collision: collision)) {
                        return false;
                    }
                }

                return true;
            }
        }
    }

    private bool MoveInDirection(WiredRuntimeContext context, WiredConfiguration config, Item[] items)
    {
        // Wall items cannot carry passengers or cause heading collisions.
        items = items.Where(item => item.IsFloorItem).ToArray();
        var carry = WiredRoomMovement.CapturePassengers(context, items);
        var changed = false;
        _directions.Retain(context.Targets.AllFurni());

        foreach (var item in items) {
            changed |= _directions.MoveHeading(item, Param(config, 0), HeadingTurnRule(Param(config, 1)), Param(config, 3) == 1,
                (x, y) => _movement.MoveFurniture(context, item, x, y, item.Rotation, null, passengers: carry),
                (x, y) => context.Room.GetGameMap().ValidTile(x, y) ? context.Room.GetGameMap().GetRoomUsers(new(x, y)).ToArray() : [],
                (furni, actor) =>
                {
                    var collision = new WiredRuntimeEvent(WiredEventKind.Collision) { Actor = actor, EventItem = furni };

                    if (ReferenceEquals(_publish, _headingPublisher) && _headingCollision?.Invoke(context, collision) is not null) {
                        return;
                    }

                    context.Publication?.Flush();
                    _publish(collision);
                }, context.Policy.Addons.Physics?.ThroughUsers);
        }

        return changed;
    }

    private bool MoveOrRotateUsers(WiredRuntimeContext context, WiredConfiguration config)
    {
        var changed = false;
        // One box sends one WiredMovements with the moves of all its users, then their turns.
        // Inside an open publication they go out with the furni entries of the firing instead.
        var moves = new List<WiredMovementComposer>();
        var turns = new List<WiredUserDirectionComposer>();

        foreach (var user in Users(context, config, "users")) {
            var collected = moves.Count;

            if (Param(config, 0) >= 0) {
                var offset = Rotation.Offset(Param(config, 0));
                // A push on a walking user replaces the step in progress in the same tick.
                // It runs from the step's start tile to the stepped-onto tile plus the push, then the walk resumes towards its goal
                // (pushed back onto the start tile, the user treadmills). Pushed on the last step, the walk ends there.
                var stepping = user.IsWalking && user.SetStep;
                var (baseX, baseY) = stepping ? (user.SetX, user.SetY) : (user.X, user.Y);
                var resume = stepping && (user.GoalX, user.GoalY) != (baseX, baseY);
                changed |= _movement.MoveAvatar(context, user, baseX + offset.X, baseY + offset.Y, true, resume ? 1 : 2, replaceStep: stepping,
                    batch: moves);

                if (moves.Count == collected && context.Publication is { Open: true } joined && joined.ContainsActor(user)) {
                    joined.SendsAsUserMovement = true;
                }
            }

            if (Param(config, 1) < 0) {
                continue;
            }

            var rotation = WiredDirectionalActions.AvatarRotation(user.RotBody, Param(config, 1));

            // A user on a seat or bed keeps the furni direction. The turn is still sent, and the status update that follows shows the old direction again. A user who sits on the floor turns.
            if (user.Statusses.ContainsKey("lay") || user.Statusses.ContainsKey("sit") && !user.IsSitting) {
                user.UpdateNeeded = true;
            }
            // The direction entry is sent even when the avatar already faces that way; only a real change needs a status update.
            else if (user.RotBody != rotation || user.RotHead != rotation) {
                user.RotBody = rotation;
                user.RotHead = rotation;
                user.UpdateNeeded = true;
            }

            var turn = new WiredUserDirectionComposer(user.VirtualId, rotation, rotation);

            if (moves.Count == collected && context.Publication is { Open: true } open) {
                open.AppendUserTurn(user, user.Movement.LifetimeId, turn);
            }
            else {
                turns.Add(turn);
            }

            changed = true;
        }

        if (moves.Count != 0 || turns.Count != 0) {
            // The chat of a Show Message in the same stack follows the WiredMovements, whichever box comes first and with or without
            // Execute in Order, so the held messages stay until the pass ends.
            context.Room.SendWiredMovement(new WiredMovementBatchComposer(moves, turns));
        }

        return changed;
    }

    /// <summary>
    /// The furniture steps this box would take now, for wf_cnd_valid_moves: rel_mov, a fixed move_rotate direction and
    /// move_to_dir's current heading. Random and target moves are not planned.
    /// </summary>
    internal IEnumerable<(Item Item, int X, int Y, int Rotation, bool Step)> PlannedMoves(WiredRuntimeContext context)
    {
        var config = context.ConfigurationOf(this);
        var name = Descriptor.CanonicalName;

        if (name is not ("wf_act_rel_mov" or "wf_act_move_rotate" or "wf_act_move_to_dir")) {
            yield break;
        }

        var slot = name == "wf_act_move_to_dir" ? "items" : "movers";

        if (!config.FurniSources.ContainsKey(slot)) {
            yield break;
        }

        foreach (var item in Furni(context, config, slot).Where(item => item.IsFloorItem)) {
            switch (name) {
                case "wf_act_rel_mov":
                    var dx = (Param(config, 0, 1) == 0 ? -1 : 1) * Param(config, 1);
                    var dy = (Param(config, 2, 1) == 0 ? -1 : 1) * Param(config, 3);

                    if (dx != 0 || dy != 0) {
                        yield return (item, item.GetX + dx, item.GetY + dy, item.Rotation, false);
                    }

                    break;
                case "wf_act_move_rotate":
                    if (Param(config, 0, -1) is >= 0 and <= 7 and var direction) {
                        var offset = Rotation.Offset(direction);
                        yield return (item, item.GetX + offset.X, item.GetY + offset.Y, item.Rotation, true);
                    }

                    break;
                default:
                    var heading = Rotation.Offset(_directions.Heading(item, Param(config, 0)));
                    yield return (item, item.GetX + heading.X, item.GetY + heading.Y, item.Rotation, false);
                    break;
            }
        }
    }

    // Editor choice -> turn rule. Right 45/90 end east, left 45/90 west, back south (mover heading north), all in the same fire,
    // and the new heading is kept on the next fire; wait stays.
    private static int HeadingTurnRule(int choice) => choice switch
    {
        0 => 6,
        1 => 3,
        2 => 1,
        3 => 4,
        4 => 2,
        5 => 0,
        6 => 5,
        _ => throw new ArgumentOutOfRangeException(nameof(choice))
    };

    private bool Teleport(WiredRuntimeContext context, RoomUser user, Item target, bool fast) => WiredActionVerbs.Teleport(context, _movement, user, target, fast);
}
