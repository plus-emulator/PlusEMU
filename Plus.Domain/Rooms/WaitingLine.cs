namespace Plus.HabboHotel.Rooms;

/// <summary>Waits for a place. Club members stand before everybody else; within each group the first to come is the first to go.</summary>
public sealed class WaitingLine<T> where T : class
{
    private readonly List<T> _clubMembers = [];
    private readonly List<T> _others = [];

    public int Count => _clubMembers.Count + _others.Count;

    public IEnumerable<T> Waiting => _clubMembers.Concat(_others);

    public bool HasRoomFor(int limit) => Count < limit;

    public void Add(T waiter, bool isClubMember) => (isClubMember ? _clubMembers : _others).Add(waiter);

    public bool Remove(T waiter) => _clubMembers.Remove(waiter) || _others.Remove(waiter);

    /// <summary>How many stand before this one, or would stand before a newcomer who is not in the line.</summary>
    public int CountBefore(T waiter, bool isClubMember)
    {
        var line = isClubMember ? _clubMembers : _others;
        var index = line.IndexOf(waiter);

        return (isClubMember ? 0 : _clubMembers.Count) + (index < 0 ? line.Count : index);
    }
}
