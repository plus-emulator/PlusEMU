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
    public DateTimeOffset? LastRaidAt => throw new NotImplementedException();

    public DateTimeOffset? LastRaiderAt => throw new NotImplementedException();

    /// <summary>The players who came with the last raid.</summary>
    public IReadOnlyList<int> Raiders => throw new NotImplementedException();

    public bool IsActive(DateTimeOffset now, RaidRule rule) => throw new NotImplementedException();

    public bool IsRaider(int userId) => throw new NotImplementedException();

    /// <summary>Counts a newcomer. Null means no raid is possible; otherwise the players whose earlier visits are not looked up yet.</summary>
    public IReadOnlyList<int>? Arrive(int userId, DateTimeOffset now, RaidRule rule) => throw new NotImplementedException();

    /// <summary>Finds the raiders nobody acted on yet, now that the regular visitors among the newcomers are known.</summary>
    public RaidFinding Find(IReadOnlyCollection<int> lookedUp, IReadOnlyCollection<int> regulars, DateTimeOffset now, RaidRule rule) =>
        throw new NotImplementedException();
}
