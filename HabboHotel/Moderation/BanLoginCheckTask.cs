using Plus.Communication.Packets.Outgoing.Moderation;
using Plus.Core.Language;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Users.Authentication;
using Plus.HabboHotel.Users.UserData;

namespace Plus.HabboHotel.Moderation;

internal class BanLoginCheckTask : IAuthenticationTask
{
    private readonly IModerationManager _moderationManager;
    private readonly IUserDataFactory _userDataFactory;
    private readonly ILanguageManager? _language;
    private readonly TimeProvider _clock;

    public BanLoginCheckTask(IModerationManager moderationManager, IUserDataFactory userDataFactory, ILanguageManager? language = null, TimeProvider? clock = null)
    {
        _language = language;
        _clock = clock ?? TimeProvider.System;
        _moderationManager = moderationManager;
        _userDataFactory = userDataFactory;
    }

    public async Task<bool> CanLogin(GameClient session, int userId)
    {
        var username = await _userDataFactory.GetUsernameForHabboById(userId);

        if (string.IsNullOrWhiteSpace(username)) {
            return false;
        }

        if (_moderationManager.HasBan(ModerationBanType.Username, username)) {
            if (_moderationManager.IsBanned(ModerationBanType.Username, username, out var ban)) {
                session.Send(BanInfoComposer.Account(ban.Reason, ban.ExpiresAt, _clock.GetUtcNow()));
            }

            return false;
        }

#pragma warning disable CS0618 // The handshake's machine id only lives on the session.
        // An IP ban holds the address as text, as users.ip_last records it.
        if (!_moderationManager.HasBan(ModerationBanType.Machine, session.MachineId) &&
            (session.RemoteAddress is not { IsVisitor: true } visitor || !_moderationManager.HasBan(ModerationBanType.Ip, visitor.Address.ToString()))) {
            return true;
        }
#pragma warning restore CS0618

        // The ban can be on somebody else's account, so its reason stays out of the message.
        if (_language != null) {
            session.Send(new UserBannedComposer(_language.TryGetValue("moderation.ban.other_account")));
        }

        return false;
    }
}
