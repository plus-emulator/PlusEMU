using System.Collections.Concurrent;
using System.Collections.Immutable;

namespace Plus.HabboHotel.Users.Messenger;

public class HabboMessenger
{
    private readonly TimeProvider _timeProvider;
    private readonly ConcurrentDictionary<int, MessengerBuddy> _friends;
    public IReadOnlyDictionary<int, MessengerBuddy> Friends => _friends;
    private readonly ConcurrentDictionary<int, MessengerRequest> _requests;
    public IReadOnlyDictionary<int, MessengerRequest> Requests => _requests;
    private readonly List<int> _outstandingFriendRequests;
    public IReadOnlyCollection<int> OutstandingFriendRequests => _outstandingFriendRequests;

    public event EventHandler<MessengerBuddyModifiedEventArgs>? FriendUpdated;
    public event EventHandler<MessengerBuddiesModifiedEventArgs>? FriendsUpdated;

    public event EventHandler<FriendRequestModifiedEventArgs>? FriendRequestUpdated;
    public event EventHandler<MessengerMessageEventArgs>? RoomInviteReceived;
    public event EventHandler<FriendStatusUpdatedEventArgs>? FriendStatusUpdated;

    public event EventHandler? StatusUpdated;

    public HabboMessenger(Dictionary<int, MessengerBuddy> friends, Dictionary<int, MessengerRequest> requests, List<int> outstandingFriendRequests, TimeProvider timeProvider)
    {
        _timeProvider = timeProvider;
        _lastMessageAt = _timeProvider.GetUtcNow().ToUniversalTime();
        _requests = new(requests);
        _friends = new(friends);
        _outstandingFriendRequests = outstandingFriendRequests;
    }

    public FriendRequestError? AddFriendRequest(MessengerRequest request)
    {
        if (_requests.TryAdd(request.FromId, request)) {
            FriendRequestUpdated?.Invoke(this, new(FriendRequestModificationType.Received, request));
        }

        return null;
    }

    public Func<int> FriendLimit { get; set; } = () => 300;

    // Called only after the request has been consumed in storage; no persistence event is raised.
    public void RemoveRequest(int fromId) => _requests.TryRemove(fromId, out _);

    // Called only after the outgoing request has been stored; refusals were decided before the store, so this only records and publishes.
    public void RecordOutgoingFriendRequest(int toId)
    {
        if (!_outstandingFriendRequests.Contains(toId)) {
            _outstandingFriendRequests.Add(toId);
        }

        FriendRequestUpdated?.Invoke(this, new(FriendRequestModificationType.Sent, new() { ToId = toId }));
    }

    public void ReceiveRoomInvite(MessengerBuddy friend, string message)
    {
        if (string.IsNullOrWhiteSpace(message)) {
            return;
        }

        RoomInviteReceived?.Invoke(this, new(friend, message));
    }

    private int _messengerSpamCount = 0;
    private DateTimeOffset? _floodStartedAt;
    private DateTimeOffset _lastMessageAt;

    private bool IncrementFloodCounter(DateTimeOffset at)
    {
        var now = at.ToUniversalTime();

        // A pause cannot bypass an active cooldown, even after the burst counter resets.
        if (_floodStartedAt is { } startedAt) {
            if (now - startedAt < TimeSpan.FromMinutes(1)) {
                return true;
            }

            _floodStartedAt = null;
            _messengerSpamCount = 0;
        }

        var timeSinceLastMessage = now - _lastMessageAt;

        if (timeSinceLastMessage > TimeSpan.FromSeconds(20)) {
            _messengerSpamCount = 0;
        }

        if (timeSinceLastMessage <= TimeSpan.FromSeconds(5)) {
            _messengerSpamCount++;
        }

        if (_messengerSpamCount >= 12) {
            _floodStartedAt = now;
            _messengerSpamCount = 0;

            return true;
        }

        return false;
    }

    public MessageError? SendMessage(string message)
    {
        if (string.IsNullOrWhiteSpace(message)) {
            return MessageError.EmptyMessage;
        }

        var sentAt = _timeProvider.GetUtcNow();

        if (IncrementFloodCounter(sentAt)) {
            return MessageError.Flooding;
        }

        _lastMessageAt = sentAt.ToUniversalTime();

        return null;
    }

    public void AddFriend(MessengerBuddy friend)
    {
        _friends.TryAdd(friend.Id, friend);
        FriendUpdated?.Invoke(this, new(BuddyModificationType.Added, friend));
        _outstandingFriendRequests.Remove(friend.Id);
    }

    private readonly Lock _categoryOrder = new();
    private MessengerCategories _categories = MessengerCategories.None;
    public MessengerCategories Categories => Volatile.Read(ref _categories);

    /// <summary>Raised after <see cref="ShowCategories"/> with the friends whose category changed.</summary>
    public event EventHandler<MessengerCategoriesShownEventArgs>? CategoriesShown;

    /// <summary>Keeps the categories for this session. Friend ids that are not friends are left out.</summary>
    public void ShowCategories(MessengerCategories categories)
    {
        var shown = categories with { FriendCategoryIds = categories.FriendCategoryIds.Where(pair => _friends.ContainsKey(pair.Key) && pair.Value != 0).ToImmutableDictionary() };

        lock (_categoryOrder) {
            var before = Interlocked.Exchange(ref _categories, shown);
            var moved = _friends.Values.Where(friend => before.CategoryOf(friend.Id) != shown.CategoryOf(friend.Id)).ToList();
            CategoriesShown?.Invoke(this, new(moved));
        }
    }

    /// <summary>Tells the client something with the current categories, so that an older list never arrives after a newer one.</summary>
    internal void TellWithCategories(Action<MessengerCategories> tell)
    {
        lock (_categoryOrder) {
            tell(_categories);
        }
    }

    public void UpdateFriend(MessengerBuddy friend) => FriendUpdated?.Invoke(this, new(BuddyModificationType.Updated, friend));

    public void RemoveFriend(MessengerBuddy friend)
    {
        if (_friends.TryRemove(friend.Id, out _)) {
            FriendUpdated?.Invoke(this, new(BuddyModificationType.Removed, friend));
        }
    }

    public void UpdateFriendStatus(MessengerBuddy friend, MessengerEventTypes eventType, string value) => FriendStatusUpdated?.Invoke(this, new(friend, eventType, value));

    public MessengerBuddy? GetFriend(int userId) => _friends.TryGetValue(userId, out var friend) ? friend : null;

    public bool FriendshipExists(int userId) => _friends.ContainsKey(userId);

    public void NotifyChangesToFriends() => StatusUpdated?.Invoke(this, EventArgs.Empty);

    public static Dictionary<int, (MessengerBuddy friend, int count)> GetRelationships(ConcurrentDictionary<int, MessengerBuddy> friends)
    {
        return friends.Values
            .Where(f => f.Relationship > 0)
            .GroupBy(f => f.Relationship)
            .ToDictionary(g => g.Key, g => (g.First(), g.Count()));
    }

}
