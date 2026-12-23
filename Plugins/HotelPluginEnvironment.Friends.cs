using System.Collections.Immutable;
using Plus.HabboHotel.Users.Messenger;
using Plus.Plugin.Protocol;

namespace Plus.Plugins;

internal sealed partial class HotelPluginEnvironment
{
    public bool IsFriend(int playerId, int otherId) =>
        _clients.GetClientByUserId(playerId)?.GetHabbo()?.Messenger?.Friends.ContainsKey(otherId) == true;

    public CallOutcome ShowFriendCategories(int playerId, IReadOnlyList<FriendCategoryRow> categories, IReadOnlyList<FriendPlacement> friends)
    {
        if (_clients.GetClientByUserId(playerId)?.GetHabbo() is not { } habbo) {
            return NotOnline;
        }

        if (habbo.Messenger is not { } messenger) {
            return new(CallStatus.Unavailable, "The friend list of the player is not loaded yet.");
        }

        messenger.ShowCategories(new(
            [.. categories.Select(category => new MessengerCategory(category.Id, category.Name))],
            friends.GroupBy(friend => friend.FriendId).ToImmutableDictionary(group => group.Key, group => group.Last().CategoryId)));

        return CallStatus.Ok;
    }
}
