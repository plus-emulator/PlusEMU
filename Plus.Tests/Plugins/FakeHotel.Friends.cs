using System.Collections.Concurrent;
using Plus.Plugin.Protocol;
using Plus.Plugins;

namespace Plus.Tests.Plugins;

internal sealed partial class FakeHotel
{
    /// <summary>The friendships of this hotel, one entry per side.</summary>
    public ConcurrentDictionary<(int Player, int Friend), bool> Friendships { get; } = new();

    /// <summary>The categories that plugins showed, by player, in order.</summary>
    public ConcurrentQueue<(int Player, FriendCategoryRow[] Categories, FriendPlacement[] Friends)> ShownCategories { get; } = new();

    public bool IsFriend(int playerId, int otherId) => IsOnline(playerId) && Friendships.ContainsKey((playerId, otherId));

    public CallOutcome ShowFriendCategories(int playerId, IReadOnlyList<FriendCategoryRow> categories, IReadOnlyList<FriendPlacement> friends)
    {
        if (!IsOnline(playerId)) {
            return CallStatus.NotFound;
        }

        ShownCategories.Enqueue((playerId, categories.ToArray(), friends.ToArray()));

        return CallStatus.Ok;
    }

    private bool IsOnline(int playerId)
    {
        lock (Online) {
            return Online.Any(player => player.Id == playerId);
        }
    }
}
