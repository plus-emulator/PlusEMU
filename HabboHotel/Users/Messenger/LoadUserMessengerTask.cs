using Plus.Core.Settings;
using Plus.HabboHotel.Friends;
using Plus.HabboHotel.Users.UserData;

namespace Plus.HabboHotel.Users.Messenger;

public class LoadUserMessengerTask : IUserDataLoadingTask
{
    private readonly IMessengerDataLoader _messengerDataLoader;
    private readonly TimeProvider _clock;
    private readonly ISettingsManager _settings;

    public LoadUserMessengerTask(IMessengerDataLoader messengerDataLoader, TimeProvider clock, ISettingsManager settings)
    {
        _messengerDataLoader = messengerDataLoader;
        _clock = clock;
        _settings = settings;
    }

    public async Task Load(Habbo habbo)
    {
        var (buddies, requests, outstanding) = await _messengerDataLoader.LoadMessenger(habbo.Id);
        habbo.Messenger = new(
            buddies.ToDictionary(buddy => buddy.Id),
            requests.ToDictionary(request => request.FromId),
            outstanding,
            _clock);
        habbo.Messenger.FriendLimit = () => Plus.HabboHotel.Subscriptions.ClubLimits.For(habbo.Access, "friends", _settings);
    }
}
