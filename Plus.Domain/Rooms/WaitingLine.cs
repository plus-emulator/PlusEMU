namespace Plus.HabboHotel.Rooms;

/// <summary>Waits for a place. Club members stand before everybody else; within each group the first to come is the first to go.</summary>
public sealed class WaitingLine<T> where T : class
{
    public int Count => throw new NotImplementedException();

    public IEnumerable<T> Waiting => throw new NotImplementedException();

    public bool HasRoomFor(int limit) => throw new NotImplementedException();

    public void Add(T waiter, bool isClubMember) => throw new NotImplementedException();

    public bool Remove(T waiter) => throw new NotImplementedException();

    /// <summary>How many stand before this one, or would stand before a newcomer who is not in the line.</summary>
    public int CountBefore(T waiter, bool isClubMember) => throw new NotImplementedException();
}
