namespace Plus.HabboHotel.Rooms;

/// <summary>A raid is at least <paramref name="Visitors"/> newcomers within <paramref name="Window"/>. It lasts until <paramref name="Calm"/> passed without more of them.</summary>
public sealed record RaidRule(int Visitors, TimeSpan Window, TimeSpan Calm);

public sealed record RaidFinding(bool HasStarted, IReadOnlyList<int> Raiders)
{
    public static RaidFinding None { get; } = new(false, []);
}

/// <summary>Watches who comes into one room, and finds the players who came with a raid.</summary>
public sealed class RaidWatch(DateTimeOffset? lastRaidAt = null)
{
    private readonly Lock _sync = new();
    private readonly Dictionary<int, Newcomer> _newcomers = [];
    private readonly HashSet<int> _raiders = [];
    private DateTimeOffset? _lastRaidAt = lastRaidAt;
    private DateTimeOffset? _lastRaiderAt = lastRaidAt;

    public DateTimeOffset? LastRaidAt
    {
        get
        {
            lock (_sync) {
                return _lastRaidAt;
            }
        }
    }

    public DateTimeOffset? LastRaiderAt
    {
        get
        {
            lock (_sync) {
                return _lastRaiderAt;
            }
        }
    }

    /// <summary>The players who came with the last raid.</summary>
    public IReadOnlyList<int> Raiders
    {
        get
        {
            lock (_sync) {
                return [.. _raiders];
            }
        }
    }

    public bool IsActive(DateTimeOffset now, RaidRule rule)
    {
        lock (_sync) {
            return _lastRaiderAt is { } last && now < last + rule.Calm;
        }
    }

    public bool IsRaider(int userId)
    {
        lock (_sync) {
            return _raiders.Contains(userId);
        }
    }

    /// <summary>Counts a newcomer. Null means no raid is possible; otherwise the players whose earlier visits are not looked up yet.</summary>
    public IReadOnlyList<int>? Arrive(int userId, DateTimeOffset now, RaidRule rule)
    {
        lock (_sync) {
            foreach (var (id, seen) in _newcomers) {
                if (now - seen.At >= rule.Window) {
                    _newcomers.Remove(id);
                }
            }

            var newcomer = _newcomers.GetValueOrDefault(userId) ?? new();
            newcomer.At = now;
            newcomer.IsHandled = false;
            _newcomers[userId] = newcomer;
            var isReturning = _raiders.Contains(userId) && IsActive(now, rule);

            return isReturning || _newcomers.Values.Count(seen => !seen.IsRegular) >= rule.Visitors
                ? [.. _newcomers.Where(seen => !seen.Value.IsLookedUp).Select(seen => seen.Key)]
                : null;
        }
    }

    /// <summary>Finds the raiders nobody acted on yet, now that the regular visitors among the newcomers are known.</summary>
    public RaidFinding Find(IReadOnlyCollection<int> lookedUp, IReadOnlyCollection<int> regulars, DateTimeOffset now, RaidRule rule)
    {
        lock (_sync) {
            foreach (var id in lookedUp) {
                if (_newcomers.TryGetValue(id, out var newcomer)) {
                    newcomer.IsLookedUp = true;
                    newcomer.IsRegular = regulars.Contains(id);
                }
            }

            var suspects = _newcomers.Where(seen => seen.Value is { IsLookedUp: true, IsRegular: false }).ToArray();
            var wasActive = IsActive(now, rule);
            var isRaid = suspects.Length >= rule.Visitors;
            var found = suspects.Where(seen => !seen.Value.IsHandled && (isRaid || wasActive && _raiders.Contains(seen.Key))).ToArray();

            if (found.Length == 0) {
                return RaidFinding.None;
            }

            if (!wasActive) {
                _raiders.Clear();
                _lastRaidAt = now;
            }

            _lastRaiderAt = now;

            foreach (var (id, newcomer) in found) {
                newcomer.IsHandled = true;
                _raiders.Add(id);
            }

            return new(!wasActive, [.. found.Select(seen => seen.Key)]);
        }
    }

    private sealed class Newcomer
    {
        public DateTimeOffset At { get; set; }

        public bool IsLookedUp { get; set; }

        public bool IsRegular { get; set; }

        public bool IsHandled { get; set; }
    }
}
