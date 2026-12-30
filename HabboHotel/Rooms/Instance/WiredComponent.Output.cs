using Plus.Communication.Packets;
using Plus.Communication.Packets.Outgoing.Rooms.Engine;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.Wired;
using Plus.HabboHotel.Items.Wired.Modern.Actions;
using Plus.HabboHotel.Items.Wired.Runtime;

namespace Plus.HabboHotel.Rooms.Instance;

public partial class WiredComponent
{
    /// <summary>
    /// A box acts: it flips to its other flash state, at most once per 500 ms state-update window; boxes hold their state
    /// between flashes. A signal antenna (not a box) flips on every signal.
    /// Under a 200 ms repeater every box of both stacks flips 600, 400, 600, 400 ms apart while the antenna flips every 200 ms; the flips share one ObjectsDataUpdate per tick.
    /// </summary>
    public void OnEvent(Item item) => Flash(item, false);

    /// <param name="flipAgain">The box flips again although it flashed in this half second (Toggle State on a box of its own stack).</param>
    /// <param name="visits">Only users whose <see cref="RoomUser.Visit"/> is at most this see the flash (<see cref="WiredRuntimeEvent.Visits"/>).
    /// A user who leaves and enters again gets no box flash for its own leave.</param>
    internal void Flash(Item item, bool flipAgain, int visits = int.MaxValue)
    {
        // Hidden wired boxes are not on the clients, so they do not flash.
        if (_room.HideWired) {
            return;
        }

        TryGet(item.Id, out var box);

        if (box != null) {
            var window = _engine.Now / WiredFlashStates.StateUpdateMilliseconds;

            lock (_flashWindows) {
                if (!flipAgain && _flashWindows.TryGetValue(item.Id, out var last) && last == window) {
                    return;
                }

                _flashWindows[item.Id] = window;
            }
        }

        item.LegacyDataString = WiredFlashStates.Next(item.LegacyDataString, box);

        lock (_pendingFlashes) {
            // A flash already in the batch keeps the wider audience.
            if (_pendingFlashes.Add(item) ? visits < int.MaxValue : _flashVisits.ContainsKey(item)) {
                _flashVisits[item] = Math.Max(visits, _flashVisits.GetValueOrDefault(item));
            }
        }
    }

    /// <summary>
    /// A variable definition shows the kind of its write in the next flash batch. Within one stack firing only the first write in the batch counts: give 5 and then add 3 in one firing shows 6 (7 on the next firing), not 2.
    /// </summary>
    internal void FlashDefinition(Item item, int kind, object? firing)
    {
        if (_room.HideWired) {
            return;
        }

        lock (_pendingFlashes) {
            if (firing != null && !_definitionFirings.Add((item.Id, firing))) {
                return;
            }

            item.LegacyDataString = WiredFlashStates.NextDefinition(item.LegacyDataString, kind);
            _pendingFlashes.Add(item);
        }
    }

    /// <summary>
    /// A furni state written by wired goes out in the tick's data batch, with the antenna flips and any due box flashes, on every wired tick and ahead of that tick's movement packet.
    /// Other data formats keep the object update. A furni whose height depends on its state first gets its ObjectUpdate with the new height and the height map, and is listed in the batch too.
    /// </summary>
    internal void PublishState(Item item, bool persist)
    {
        if (!item.IsFloorItem || item.ExtraData is not Plus.HabboHotel.Items.DataFormat.LegacyDataFormat) {
            item.UpdateState(persist, true);

            return;
        }

        item.UpdateState(persist, item.Definition.AdjustableHeights.Count > 1);
        Plus.HabboHotel.Items.ConfigurationItemStates.StateChanged(item);

        lock (_pendingFlashes) {
            _pendingFlashes.Add(item);
        }
    }

    /// <summary>
    /// A counter value written by Wired (Start reset, Reset, Adjust Clock) goes out in the same ObjectsDataUpdate as the event's flashes, each counter once with its last value. Other data formats keep their own frame.
    /// </summary>
    internal bool TryQueueBatchData(Item item)
    {
        if (!item.IsFloorItem || item.ExtraData is not Plus.HabboHotel.Items.DataFormat.LegacyDataFormat) {
            return false;
        }

        lock (_pendingFlashes) {
            _pendingFlashes.Add(item);
        }

        return true;
    }

    /// <summary>
    /// Every save of a selector sends its resting state: 3 (green) with "Filter existing selection", 0 (orange) without; Invert is not
    /// a colour. ObjectDataUpdate goes right after UpdateSelector. Room entry lists the last state, flashes included.
    /// </summary>
    private void ShowRestingState(IWiredItem box)
    {
        var state = WiredFlashStates.RestingState(box)?.ToString(System.Globalization.CultureInfo.InvariantCulture);

        if (state == null) {
            return;
        }

        box.Item.LegacyDataString = state;
        box.Item.UpdateState(true, false);

        // A single ObjectDataUpdate. Hidden boxes are not on the clients; they show the state when they come back.
        if (!_room.HideWired) {
            _room.SendObjectData(box.Item, state, false);
        }
    }

    /// <summary>
    /// Holds the ObjectUpdate of a furni that a firing moved without WiredMovements. <see cref="FlushFlashData"/> sends it first, with the state the furni ends on.
    /// With No Move Animation, a furni that changes again on its own tile in the same firing, having never left it, is sent as a WiredMovements entry instead.
    /// The method then returns true and the caller sends that entry. A furni that only turns on its own tile with No Move Animation is also sent as a WiredMovements entry, at the flush.
    /// </summary>
    internal bool DeferObjectUpdate(Item item, bool onItsTile, bool noAnimation, bool turned = false)
    {
        lock (_pendingFlashes) {
            return _objectUpdates.Defer(item, onItsTile, noAnimation, turned);
        }
    }

    private void SendDeferredObjectUpdates()
    {
        Item[]? items;
        HashSet<Item>? turned;

        lock (_pendingFlashes) {
            if (!_objectUpdates.TryTake(out items, out turned)) {
                return;
            }
        }

        foreach (var item in items) {
            if (!ReferenceEquals(_room.GetRoomItemHandler().GetItem(item.Id), item) || FurniVisibility.IsConcealed(_room, item)) {
                continue;
            }

            if (turned.Contains(item)) {
                _room.SendPacket(new WiredMovementComposer(1, (int)item.Id, item.GetX, item.GetY, item.GetZ, item.GetX, item.GetY, item.GetZ, item.Rotation, item.Rotation, 0));

                continue;
            }

            var snapshot = RoomItemSnapshot.Capture(item);
            _room.SendPacket(new ObjectUpdateComposer(snapshot));
            _room.SendPacket(new FurnitureMetadataComposer([snapshot]));
        }
    }

    /// <summary>
    /// Sends the flashed boxes' states and Wired's furni state writes together, at the end of the pass that made them. Each box flips at most
    /// once per 500 ms window (see <see cref="OnEvent"/>); the room has no shared flash interval. A box flash goes out in the same batch as the chat that fired it, and two stacks fired 200 ms apart
    /// flash 200 ms apart.
    /// </summary>
    internal void FlushFlashes()
    {
        FlushFlashData();

        Action[] messages;

        lock (_pendingFlashes) {
            messages = [.. _afterFlash];
            _afterFlash.Clear();
        }

        foreach (var send in messages) {
            send();
        }
    }

    /// <summary>
    /// Sends only the ObjectsDataUpdate of <see cref="FlushFlashes"/> and keeps the held messages. The ObjectsDataUpdate and the WiredMovements of one firing are adjacent, so a movement flush sends the messages after its WiredMovements.
    /// </summary>
    internal void FlushFlashData()
    {
        SendDeferredObjectUpdates();

        Item[] items;
        Dictionary<Item, int> visits;
        IServerPacket[] movements;

        lock (_pendingFlashes) {
            if (_pendingFlashes.Count == 0 && _afterFlash.Count == 0 && _heldMovements.Count == 0) {
                return;
            }

            movements = [.. _heldMovements];
            _heldMovements.Clear();

            items = [.. _pendingFlashes.Where(item => ReferenceEquals(_room.GetRoomItemHandler().GetItem(item.Id), item))];
            _pendingFlashes.Clear();
            visits = new(_flashVisits);
            _flashVisits.Clear();
            // The first-write rule of FlashDefinition covers one batch, so a flush in the middle of a firing (such as before a
            // movement) lets that firing's next write show again.
            _definitionFirings.Clear();
        }

        if (items.Length > 0) {
            _room.SendObjectsData(FlashOrder(items), visits);
        }

        foreach (var movement in movements) {
            _room.SendPacket(movement);
        }
    }

    internal bool HoldsMovements => _movementHolds > 0;

    /// <summary>
    /// Sends a WiredMovements after the pending ObjectsDataUpdate. While a click runs its stacks, it waits for the end of the click, so
    /// the states that the click's other effects write still go out before it. A click whose stack toggles furni and turns the user sends one ObjectsDataUpdate with the flashes and the new states, then the
    /// WiredMovements, whichever effect runs first.
    /// </summary>
    internal void SendWiredMovement(IServerPacket packet)
    {
        if (_movementHolds > 0) {
            lock (_pendingFlashes) {
                _heldMovements.Add(packet);
            }

            return;
        }

        FlushFlashData();
        _room.SendPacket(packet);
    }

    /// <summary>
    /// Like <see cref="AfterFlash(Action)"/>, but a message from a stack that a Send Signal reached during a say waits for the echo of the
    /// say. It comes after the echo, in the same millisecond. <see cref="FinishSpeech"/> sends it.
    /// </summary>
    internal void AfterFlash(Action send, WiredRuntimeContext context)
    {
        if (!_engine.OutputFollowsEcho(context)) {
            AfterFlash(send);

            return;
        }

        lock (_pendingFlashes) {
            _afterEcho.Add(send);
        }
    }

    /// <summary>Holds the work of a stack that a say runs until the line itself is sent. Returns false outside a say.</summary>
    internal bool AfterSay(Action work)
    {
        if (!_inSpeech) {
            return false;
        }

        lock (_pendingFlashes) {
            _afterEcho.Add(work);
        }

        return true;
    }

    // The held messages join the pass's flash, so they still follow the flash batch like every other stack message.
    private void ReleaseAfterEcho()
    {
        lock (_pendingFlashes) {
            _afterFlash.AddRange(_afterEcho);
            _afterEcho.Clear();
        }
    }

    /// <summary>
    /// Sends a stack's chat output after the pass's flash: the flash comes before the message a stack shows (and before the speaker's chat), while packets such as YouArePlayingGame or AvatarEffect go out at once.
    /// </summary>
    internal void AfterFlash(Action send)
    {
        lock (_pendingFlashes) {
            _afterFlash.Add(send);
        }
    }

    /// <summary>
    /// The tick's data batch lists the furni states written by Wired first, then the trigger box, then the stack's other boxes (walks-on [trigger, show_message]; periodically [colour tile, trigger, toggle_state]).
    /// </summary>
    internal static Item[] FlashOrder(IEnumerable<Item> items) => [.. items.OrderBy(item => !item.IsWired ? 0
        : item.Definition.InteractionType == InteractionType.WiredTrigger ? 1 : 2)];
}
