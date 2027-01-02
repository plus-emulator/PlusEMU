using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Users;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Helpers;

public readonly record struct HelperCounts(int Guides, int Helpers, int Guardians);

public sealed class HelperOnDuty(GameClient session, HelperDuties duties, DateTimeOffset now)
{
    public GameClient Session { get; } = session;
    public Habbo Habbo { get; } = session.GetHabbo();
    public HelperDuties Duties { get; set; } = duties;
    public DateTimeOffset FreeSince { get; set; } = now;

    /// <summary>The time on duty up to here is already counted for the achievement.</summary>
    public DateTimeOffset CountedUntil { get; set; } = now;
}

/// <summary>Who is on duty and who already takes part in a help session or chat review. Every call happens under <see cref="Gate"/>.</summary>
[Singleton]
public interface IHelperRoster
{
    /// <summary>The one lock of the helper services. Never take the wallet lock of a player under it: a disconnect holds that lock first.</summary>
    Lock Gate { get; }

    HelperCounts Counts { get; }
    IReadOnlyCollection<HelperOnDuty> Members { get; }
    HelperOnDuty? Find(int userId);
    void Enter(GameClient session, HelperDuties duties, DateTimeOffset now);
    void Leave(int userId);

    /// <summary>Everybody on duty for this work, the one who is free for the longest time first.</summary>
    IReadOnlyList<HelperOnDuty> OnDuty(HelperDuties duty);

    bool IsBusy(int userId);
    void Occupy(int userId);
    void Release(int userId, DateTimeOffset now);
}

public sealed class HelperRoster : IHelperRoster
{
    private readonly Dictionary<int, HelperOnDuty> _members = [];
    private readonly HashSet<int> _busy = [];

    public Lock Gate { get; } = new();

    public HelperCounts Counts => new(Count(HelperDuties.Tours), Count(HelperDuties.Help), Count(HelperDuties.ChatReviews));

    public IReadOnlyCollection<HelperOnDuty> Members => _members.Values;

    public HelperOnDuty? Find(int userId) => _members.GetValueOrDefault(userId);

    public void Enter(GameClient session, HelperDuties duties, DateTimeOffset now)
    {
        if (_members.TryGetValue(session.GetHabbo().Id, out var member) && ReferenceEquals(member.Habbo, session.GetHabbo())) {
            member.Duties = duties;

            return;
        }

        _members[session.GetHabbo().Id] = new(session, duties, now);
    }

    public void Leave(int userId) => _members.Remove(userId);

    public IReadOnlyList<HelperOnDuty> OnDuty(HelperDuties duty) =>
        [.. _members.Values.Where(member => member.Duties.HasFlag(duty)).OrderBy(member => member.FreeSince).ThenBy(member => member.Habbo.Id)];

    public bool IsBusy(int userId) => _busy.Contains(userId);

    public void Occupy(int userId) => _busy.Add(userId);

    public void Release(int userId, DateTimeOffset now)
    {
        if (_busy.Remove(userId) && _members.TryGetValue(userId, out var member)) {
            member.FreeSince = now;
        }
    }

    private int Count(HelperDuties duty) => _members.Values.Count(member => member.Duties.HasFlag(duty));
}
