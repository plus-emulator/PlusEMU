using Plus.HabboHotel.Campaigns;
using Plus.HabboHotel.Habbicons;
using Plus.HabboHotel.Catalog.BuildersClub;
using Plus.HabboHotel.Subscriptions;
using Plus.Communication.Packets;
using Plus.Communication.Packets.Outgoing.Handshake;
using Plus.Communication.Packets.Outgoing.Inventory.Achievements;
using Plus.Communication.Packets.Outgoing.Inventory.AvatarEffect;
using Plus.Communication.Packets.Outgoing.Inventory.AvatarEffects;
using Plus.Communication.Packets.Outgoing.Moderation;
using Plus.Communication.Packets.Outgoing.Navigator;
using Plus.Communication.Packets.Outgoing.Newcomers;
using Plus.Communication.Packets.Outgoing.Notifications;
using Plus.Communication.Packets.Outgoing.Rooms.Session;
using Plus.Communication.Packets.Outgoing.Sound;
using Plus.Core;
using Plus.Core.Language;
using Plus.Core.Settings;
using Plus.HabboHotel.Achievements;
using Plus.HabboHotel.Badges;
using Plus.HabboHotel.Cache;
using Plus.HabboHotel.Groups;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items.MysteryBoxes;
using Plus.HabboHotel.Moderation;
using Plus.HabboHotel.Navigator;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Quests;
using Plus.HabboHotel.Quests.DailyTasks;
using Plus.HabboHotel.Rewards;
using Plus.HabboHotel.Users.Effects;
using Plus.HabboHotel.Users.Newcomers;
using Plus.HabboHotel.Users.Newcomers.Guide;
using Plus.HabboHotel.Users.Process;
using Plus.Plugins;

namespace Plus.HabboHotel.Users.Authentication;

public interface ISsoLoginService
{
    Task Login(GameClient session, string sso);
    Task Resume(GameClient session, int userId, uint roomId);
}

public sealed class SsoLoginService : ISsoLoginService
{
    private readonly ClientAccessLists _clientAccessLists;
    private readonly IHabbiconService? _habbicons;
    private readonly IHabbiconAchievementService? _habbiconAchievements;
    private readonly IAuthenticator _authenticate;
    private readonly IPlannedShutdown? _plannedShutdown;
    private readonly IBadgeManager _badgeManager;
    private readonly IModerationManager _moderationManager;
    private readonly IModeratorTicketService _tickets;
    private readonly IAchievementShowcaseService _achievementShowcase;
    private readonly ICacheManager _cacheManager;
    private readonly ILanguageManager _languageManager;
    private readonly ISettingsManager _settingsManager;
    private readonly IRewardManager _rewardManager;
    private readonly IRewardTrackManager _rewardTracks;
    private readonly ClubLifecycle _clubLifecycle;
    private readonly IUserProcessFactory _processFactory;
    private readonly IAvatarEffectService _avatarEffects;
    private readonly ICampaignCalendarService _calendars;
    private readonly IBuildersClubService? _buildersClub;
    private readonly IDailyTaskManager? _dailyTasks;
    private readonly IMysteryBoxService? _mysteryBoxes;
    private readonly IGamePlugins? _plugins;
    private readonly IGroupInvitationService? _groupInvitations;
    private readonly INewcomerService? _newcomers;
    private readonly INewcomerJourneyService? _journeys;

    public SsoLoginService(IAuthenticator authenticate,
        IBadgeManager badgeManager,
        IModerationManager moderationManager,
        IAchievementShowcaseService achievementShowcase,
        ICacheManager cacheManager,
        ILanguageManager languageManager,
        ISettingsManager settingsManager,
        IRewardManager rewardManager, ClubLifecycle clubLifecycle, ClientAccessLists clientAccessLists,
        IUserProcessFactory processFactory, IModeratorTicketService tickets, IAvatarEffectService avatarEffects, IRewardTrackManager rewardTracks, ICampaignCalendarService calendars,
        IBuildersClubService? buildersClub = null, IDailyTaskManager? dailyTasks = null,
        IPlannedShutdown? plannedShutdown = null, IHabbiconService? habbicons = null,
        IHabbiconAchievementService? habbiconAchievements = null, IMysteryBoxService? mysteryBoxes = null, IGamePlugins? plugins = null,
        IGroupInvitationService? groupInvitations = null, INewcomerService? newcomers = null, INewcomerJourneyService? journeys = null)
    {
        _newcomers = newcomers;
        _journeys = journeys;
        _groupInvitations = groupInvitations;
        _plugins = plugins;
        _mysteryBoxes = mysteryBoxes;
        _plannedShutdown = plannedShutdown;
        _habbicons = habbicons;
        _habbiconAchievements = habbiconAchievements;
        _buildersClub = buildersClub;
        _dailyTasks = dailyTasks;
        _authenticate = authenticate;
        _calendars = calendars;
        _rewardTracks = rewardTracks;
        _avatarEffects = avatarEffects;
        _badgeManager = badgeManager;
        _moderationManager = moderationManager;
        _tickets = tickets;
        _achievementShowcase = achievementShowcase;
        _cacheManager = cacheManager;
        _languageManager = languageManager;
        _settingsManager = settingsManager;
        _rewardManager = rewardManager;
        _clubLifecycle = clubLifecycle;
        _clientAccessLists = clientAccessLists;
        _processFactory = processFactory;
    }

    public async Task Login(GameClient session, string sso)
    {
        var error = await _authenticate.AuthenticateUsingSSO(session, sso);

        if (error == null) {
            session.UpdateResumeState();
            session.Send(new AuthenticationOkComposer(session.GetHabbo().Id, session.IsOlderClient ? null : _newcomers?.LoginActions(session.GetHabbo())));

            // TODO @80O: Move to individual incoming message handlers.
            session.Send(new AvatarEffectsComposer(_avatarEffects.Capture(session.GetHabbo())));
            session.Send(new NavigatorSettingsComposer(GlobalHomeRoom.For(session.GetHabbo().HomeRoom, _settingsManager)));
            session.Send(new FavouritesComposer(session.GetHabbo().FavoriteRooms));
            session.Send(new FigureSetIdsComposer(session.GetHabbo().Clothing?.GetClothingParts ?? []));
            _groupInvitations?.SendCount(session);

            if (_newcomers != null) {
                session.Send(new NoobnessLevelComposer(_newcomers.LevelOf(session.GetHabbo())));
            }

            session.Send(new UserRightsComposer(UserRightsSnapshot.Capture(session.GetHabbo().Access)));
            _clientAccessLists.Send(session.GetHabbo());
            session.Send(new AvailabilityStatusComposer(_plannedShutdown?.IsPending == true));

            if (_habbicons is not null && _habbiconAchievements is not null) {
                _habbiconAchievements.Reconcile(session, _habbicons.Load(session.GetHabbo().Id));
            }

            session.Send(new AchievementScoreComposer(session.GetHabbo().HabboStats?.AchievementPoints ?? 0));

            if (_newcomers != null) {
                session.Send(new IsFirstLoginOfDayComposer(_newcomers.IsFirstLoginOfDay(session.GetHabbo())));
            }

            session.Send(new CfhTopicsInitComposer(CfhTopicCategorySnapshot.Capture(_moderationManager.UserActionPresets)));
            _achievementShowcase.ShowDefinitions(session);
            session.Send(SoundSettingsComposer.For(session.GetHabbo()));
            //SendMessage(new TalentTrackLevelComposer());
            // The Builders Club status follows the login unasked.
            _buildersClub?.SendStatus(session);
            _mysteryBoxes?.SendKeys(session);


            foreach (var role in session.GetHabbo().Access.Roles) {
                if (!string.IsNullOrEmpty(role.BadgeCode) && session.GetHabbo().Inventory?.Badges.HasBadge(role.BadgeCode) == false) {
                    await _badgeManager.GiveBadge(session.GetHabbo(), role.BadgeCode);
                }
            }

            StartSession(session.GetHabbo(), resumed: false);

            if (session.GetHabbo().Access.Can(PermissionKeys.ModerationTickets)) {
                _tickets.SendInitialization(session);
            }

            if (_settingsManager.TryGetValue("user.login.message.enabled") == "1") {
                session.Send(new MOTDNotificationComposer(_languageManager.TryGetValue("user.login.message")));
            }

            _rewardManager.CheckRewards(session);
            _rewardTracks.SendTracks(session);
            // The client never asks for its daily tasks at login, yet the toolbar counts the claimable ones (DailyTasksController.updateUnseenTasks).
            _dailyTasks?.SendActive(session);
            _calendars.Present(session);
            _journeys?.OfferToOldPlayer(session);

            if (session.GetHabbo() is { } loggedIn) {
                _plugins?.PlayerLoggedIn(loggedIn);
            }
        }
        else {
            Refuse(session, error.Value);
        }
    }

    public async Task Resume(GameClient session, int userId, uint roomId)
    {
        if (await _authenticate.Resume(session, userId) is { } error) {
            Refuse(session, error);

            return;
        }

        var habbo = session.GetHabbo();
        StartSession(habbo, resumed: true);
        _plugins?.PlayerLoggedIn(habbo);
        session.UpdateResumeState();
        habbo.AdmittedRoomId = roomId;
        session.Send(roomId == 0 ? new CloseConnectionComposer() : new RoomForwardComposer(roomId));
    }

    private void StartSession(Habbo habbo, bool resumed)
    {
        if (!_cacheManager.ContainsUser(habbo.Id)) {
            _cacheManager.GenerateUser(habbo.Id);
        }

        if (!resumed) {
            _clubLifecycle.Normalize(habbo);
        }

        habbo.InitProcess(_processFactory);
    }

    private static void Refuse(GameClient session, AuthenticationError error)
    {
        // A bare close makes the client retry a spent ticket.
        if (error != AuthenticationError.SessionClosed) {
            session.Send(new GenericErrorComposer(GenericError.AuthenticationFailed));
            session.Send(new DisconnectReasonComposer(DisconnectReason.InvalidLoginTicket));
        }

        session.Disconnect();
    }
}
