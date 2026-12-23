using System.Collections.Immutable;

namespace Plus.HabboHotel.Users.Messenger;

public sealed record MessengerCategory(int Id, string Name);

/// <summary>The categories that the friend list shows, and the category of each friend. A friend without an entry is in category 0.</summary>
public sealed record MessengerCategories(ImmutableArray<MessengerCategory> Categories, ImmutableDictionary<int, int> FriendCategoryIds)
{
    public static readonly MessengerCategories None = new([], ImmutableDictionary<int, int>.Empty);

    public int CategoryOf(int friendId) => FriendCategoryIds.GetValueOrDefault(friendId);
}
