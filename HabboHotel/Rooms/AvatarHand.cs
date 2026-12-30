using Plus.HabboHotel.Quests;

namespace Plus.HabboHotel.Rooms;

internal readonly record struct HandItem(int Id, int Ticks, long Revision)
{
    internal bool Active => Id > 0 && Ticks > 0;
}

internal sealed class AvatarHand(RoomUser avatar)
{
    private readonly Lock _sync = new();
    private long _revision;
    private bool _passing;
    private int _deliveries;
    private volatile bool _refresh;

    internal HandItem Snapshot
    {
        get
        {
            lock (_sync) {
                return Current;
            }
        }
    }

    internal bool IsCurrent(HandItem hand)
    {
        lock (_sync) {
            return _revision == hand.Revision && avatar.CarryItemId == hand.Id;
        }
    }

    private HandItem Current => new(avatar.CarryItemId, avatar.CarryTimer, _revision);

    private HandItem Replace(int item, int ticks)
    {
        avatar.CarryItemId = item;
        avatar.CarryTimer = ticks;
        _revision++;
        _passing = false;
        _refresh = false;

        return Current;
    }

    internal HandItem SetSilently(int item, int ticks)
    {
        lock (_sync) {
            return Replace(item, ticks);
        }
    }

    internal void HideForEffect(HandItem captured)
    {
        HandItem empty;

        lock (_sync) {
            if (captured.Id <= 0 || captured.Revision != _revision || captured.Id != avatar.CarryItemId) {
                return;
            }

            empty = Replace(0, 0);
        }

        avatar.AttachedRoom?.SendHandItem(avatar, empty);
    }

    internal void HideForDance()
    {
        lock (_sync) {
            if (avatar.CarryItemId > 0) {
                Replace(0, avatar.CarryTimer);
            }
        }
    }

    internal HandItem Carry(int item)
    {
        if (avatar.AttachedRoom is not { } room) {
            return default;
        }

        int previous;
        HandItem held;

        lock (_sync) {
            previous = avatar.CarryItemId;
            held = Replace(item, item > 0 ? 240 : 0);
        }

        room.SendHandItem(avatar, held);

        if (item > 0 && item != previous && avatar.GetClient() is { } client) {
            avatar.RewardTracks.Progress(client, RewardTrackActions.FindHandItem, 1, item.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        return held;
    }

    internal bool BeginDelivery(HandItem hand)
    {
        lock (_sync) {
            if (hand.Revision != _revision) {
                return false;
            }

            // Allow one replacement inside a send. Further replacements share one refresh on the next tick.
            if (_deliveries >= 2) {
                _refresh = true;

                return false;
            }

            _deliveries++;

            return true;
        }
    }

    internal void EndDelivery()
    {
        lock (_sync) {
            _deliveries--;
        }
    }

    internal void RefreshIfChanged(HandItem sent)
    {
        lock (_sync) {
            if (sent.Id != avatar.CarryItemId) {
                _refresh = true;
            }
        }
    }

    internal void Tick()
    {
        if (Volatile.Read(ref avatar.CarryItemId) <= 0 && !_refresh) {
            return;
        }

        HandItem update;

        lock (_sync) {
            if (avatar.CarryItemId > 0 && --avatar.CarryTimer <= 0) {
                update = Replace(0, 0);
            }
            else if (_refresh && _deliveries == 0) {
                _refresh = false;
                update = Current;
            }
            else {
                return;
            }
        }

        avatar.AttachedRoom?.SendHandItem(avatar, update);
    }

    internal HandItem? BeginPass()
    {
        lock (_sync) {
            if (_passing || !Current.Active) {
                return null;
            }

            _passing = true;

            return Current;
        }
    }

    internal void EndPass(HandItem gift, bool delivered)
    {
        HandItem empty;

        lock (_sync) {
            // A reward can put a new copy of the same item in this hand.
            if (_revision != gift.Revision) {
                return;
            }

            _passing = false;

            if (!delivered || avatar.CarryItemId != gift.Id) {
                return;
            }

            empty = Replace(0, 0);
        }

        avatar.AttachedRoom?.SendHandItem(avatar, empty);
    }
}
