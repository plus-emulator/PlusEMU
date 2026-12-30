using System.Diagnostics.CodeAnalysis;
using Plus.HabboHotel.Items;

namespace Plus.HabboHotel.Rooms.Instance;

/// <summary>
/// The furni whose ObjectUpdate waits for the next flash batch, and how each of them changed since the last one.
/// It has no lock of its own: the caller holds the lock of the flash batch around every call.
/// </summary>
internal sealed class WiredDeferredObjectUpdates
{
    private readonly List<Item> _pending = [];
    private readonly HashSet<Item> _changedInPlace = [];
    private readonly HashSet<Item> _changedTile = [];
    private readonly HashSet<Item> _turnedInPlace = [];

    /// <summary>
    /// Holds the update of a changed furni. Returns true when the furni changed again on its own tile without animation, having never left it.
    /// Its update is then no longer held, and the caller sends the change as a WiredMovements entry.
    /// </summary>
    public bool Defer(Item item, bool onItsTile, bool noAnimation, bool turned)
    {
        if (!onItsTile) {
            _changedInPlace.Remove(item);
            _changedTile.Add(item);
            _turnedInPlace.Remove(item);
        }
        else if (_changedInPlace.Contains(item) && noAnimation) {
            _pending.Remove(item);
            _turnedInPlace.Remove(item);

            return true;
        }
        else if (!_changedTile.Contains(item)) {
            _changedInPlace.Add(item);

            if (turned && noAnimation) {
                _turnedInPlace.Add(item);
            }
        }

        if (!_pending.Contains(item)) {
            _pending.Add(item);
        }

        return false;
    }

    /// <summary>Takes the held furni in the order they were first held, and starts a new batch. Returns false when none is held.</summary>
    /// <param name="turned">The furni that only turned on their own tile without animation.</param>
    public bool TryTake([NotNullWhen(true)] out Item[]? items, [NotNullWhen(true)] out HashSet<Item>? turned)
    {
        _changedInPlace.Clear();
        _changedTile.Clear();

        if (_pending.Count == 0) {
            _turnedInPlace.Clear();
            (items, turned) = (null, null);

            return false;
        }

        items = [.. _pending];
        _pending.Clear();
        turned = [.. _turnedInPlace];
        _turnedInPlace.Clear();

        return true;
    }
}
