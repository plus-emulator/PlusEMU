namespace Plus.Plugin;

/// <summary>A category in the friend list of a player, such as "School".</summary>
/// <param name="Id">From 1 up, and one id per category. 0 is the friends without a category.</param>
/// <param name="Name">From 1 to <see cref="FriendCategories.LongestName"/> characters, without control characters such as a line break.</param>
public sealed record FriendCategory(int Id, string Name);

/// <summary>The categories that the friend list of a player shows, and the category of each friend.</summary>
/// <param name="Categories">In the order that the friend list shows them, at most <see cref="MostCategories"/>.</param>
/// <param name="Friends">The category id of each friend. A friend who is not in it, or who has 0, is in no category.</param>
public sealed record FriendCategories(IReadOnlyList<FriendCategory> Categories, IReadOnlyDictionary<PlayerId, int> Friends)
{
    public const int MostCategories = 100;
    public const int LongestName = 50;

    public static readonly FriendCategories None = new([], new Dictionary<PlayerId, int>());
}
