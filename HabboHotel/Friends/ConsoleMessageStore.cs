using Plus.Database;

namespace Plus.HabboHotel.Friends;

public interface IConsoleMessageStore
{
    /// <summary>Logs the message and, for an offline recipient, queues it in the same transaction. Returns the log id.</summary>
    Task<int> Record(int senderId, int recipientId, ConsoleContent content, bool queueOffline);

    /// <summary>Up to <paramref name="limit"/> messages between both users with an id below <paramref name="beforeId"/> (0 for the newest), oldest first.</summary>
    Task<IReadOnlyList<ConsoleMessage>> History(int userId, int friendId, int beforeId, int limit);

    /// <summary>Removes and returns the messages queued for the user, oldest first.</summary>
    Task<IReadOnlyList<ConsoleMessage>> TakeOffline(int userId);
}

public sealed class ConsoleMessageStore(IDatabase database, TimeProvider clock) : IConsoleMessageStore
{
    public Task<int> Record(int senderId, int recipientId, ConsoleContent content, bool queueOffline) => throw new NotImplementedException();

    public Task<IReadOnlyList<ConsoleMessage>> History(int userId, int friendId, int beforeId, int limit) => throw new NotImplementedException();

    public Task<IReadOnlyList<ConsoleMessage>> TakeOffline(int userId) => throw new NotImplementedException();
}
