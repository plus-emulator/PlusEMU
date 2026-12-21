using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Habbicons;
using Plus.HabboHotel.Quests;
using Plus.HabboHotel.Rooms.Chat.Filter;
using Plus.HabboHotel.Users.Messenger;
using Plus.Utilities;

namespace Plus.HabboHotel.Friends;

/// <summary>Delivers messenger output without packet or composer types; the communication layer renders it.</summary>
public interface IMessengerCommunicationOutput
{
    void InstantMessageError(GameClient session, MessengerMessageErrors error, int userId);
    void Notice(GameClient session, string text);
    void ConsoleMessage(GameClient session, int chatId, ConsoleMessage message, int confirmationId);
    void ConsoleHistory(GameClient session, int chatId, IReadOnlyList<ConsoleMessage> messages);
    void Habbicons(GameClient session, HabbiconSnapshot habbicons);
}

public interface IMessengerCommunicationService
{
    Task SendMessage(GameClient session, int friendId, string text, int confirmationId);
    Task SendHabbicon(GameClient session, int friendId, int habbiconId, int confirmationId);
    Task SendHistory(GameClient session, int friendId, string beforeMessageId);
    Task RequestFriend(GameClient session, string username);
}

public sealed class MessengerCommunicationService(
    IWordFilterManager wordFilter,
    IMessengerDataLoader messengerData,
    IConsoleMessageStore consoleMessages,
    IHabbiconService habbicons,
    IQuestManager quests,
    IRewardTrackManager rewards,
    IMessengerCommunicationOutput output,
    IMessengerFriendMutationService friends,
    IGameClientManager clients) : IMessengerCommunicationService
{
    // `messenger_offline_messages.message` holds 255 characters.
    private const int MaxMessageLength = 255;

    public Task SendMessage(GameClient session, int friendId, string text, int confirmationId) => throw new NotImplementedException();

    public Task SendHabbicon(GameClient session, int friendId, int habbiconId, int confirmationId) => throw new NotImplementedException();

    public Task SendHistory(GameClient session, int friendId, string beforeMessageId) => throw new NotImplementedException();

    public async Task RequestFriend(GameClient session, string username)
    {
        var (userId, blocked) = await messengerData.CanReceiveFriendRequests(username);

        if (userId == 0 || blocked) {
            return;
        }

        // Accepting is decided under the account holds, so only a newly stored outgoing request earns the reward.
        var outcome = await friends.SendRequestAsync(session.GetHabbo(), userId);

        if (outcome.Error != null) {
            return;
        }

        if (!outcome.Accepted) {
            rewards.Progress(session, RewardTrackActions.RequestFriend);
        }

        quests.ProgressUserQuest(session, QuestType.SocialFriend);
    }
}
