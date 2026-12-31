using Plus.HabboHotel.Items;

namespace Plus.HabboHotel.Rooms;

public partial class RoomItemHandling
{
    private long _floorRevision;
    internal long FloorRevision => Volatile.Read(ref _floorRevision);

    private bool TryAddFloorItem(Item item)
    {
        if (!_floorItems.TryAdd(item.Id, item)) {
            return false;
        }

        Interlocked.Increment(ref _floorRevision);

        return true;
    }

    private bool TryRemoveFloorItem(Item item)
    {
        if (!_floorItems.TryRemove(new KeyValuePair<uint, Item>(item.Id, item))) {
            return false;
        }

        Interlocked.Increment(ref _floorRevision);

        return true;
    }

    private void ClearFloorItems()
    {
        _floorItems.Clear();
        Interlocked.Increment(ref _floorRevision);
    }

    private sealed record Disablers(long Revision, int FloorCount, uint[] Ids);
    private Disablers? _disablers;

    internal bool WiredDisabled()
    {
        var revision = FloorRevision;
        var cached = Volatile.Read(ref _disablers);

        // A prepopulated floor has no admission history. Check its size until the first tracked change.
        if (cached == null || cached.Revision != revision || revision == 0 && cached.FloorCount != _floorItems.Count) {
            var count = revision == 0 ? _floorItems.Count : 0;
            List<uint>? ids = null;

            foreach (var (id, item) in _floorItems) {
                if (item.Definition.InteractionType == InteractionType.WiredDisabler) {
                    (ids ??= []).Add(id);
                }
            }

            cached = new(revision, count, ids?.ToArray() ?? []);
            Volatile.Write(ref _disablers, cached);
        }

        foreach (var id in cached.Ids) {
            if (!_floorItems.TryGetValue(id, out var item) || item.Definition.InteractionType != InteractionType.WiredDisabler) {
                Volatile.Write(ref _disablers, null);

                return FindFloor(candidate => candidate.Definition.InteractionType == InteractionType.WiredDisabler
                    && candidate.LegacyDataString == "1") != null;
            }

            if (item.LegacyDataString == "1") {
                return true;
            }
        }

        return false;
    }
}
