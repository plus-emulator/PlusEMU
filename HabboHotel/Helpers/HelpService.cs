using Microsoft.Extensions.Logging;
using Plus.Communication.Packets;
using Plus.Communication.Packets.Outgoing.Help;
using Plus.Communication.Packets.Outgoing.Moderation;
using Plus.Core;
using Plus.Core.Settings;
using Plus.HabboHotel.Achievements;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Moderation;
using Plus.HabboHotel.Rooms.Chat.Filter;
using Plus.HabboHotel.Users;
using Plus.Utilities;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Helpers;

/// <summary>The requests of players for a tour or for help: the queue, the offers to helpers, and the chat between the two players.</summary>
[Singleton]
public interface IHelpService
{
    /// <summary>The request or session the player is part of, or null.</summary>
    PendingHelpTicket? PendingTicket(GameClient session);

    void Ask(GameClient session, int type, string description);

    /// <summary>The player who asked takes the request back.</summary>
    void Cancel(GameClient session);

    void Decide(GameClient session, bool isAccepted);
    void Say(GameClient session, string message);
    void SetTyping(GameClient session, bool isTyping);
    void ShowRequesterRoom(GameClient session);
    void InviteRequester(GameClient session);
    void Resolve(GameClient session);
    void Report(GameClient session, string message);

    /// <summary>Closes the last window of a session. From the player who asked it also rates the helper.</summary>
    void CloseWithFeedback(GameClient session, bool isHelpful);

    /// <summary>Takes back the offer a helper did not answer. Returns false when the helper is in a session.</summary>
    bool Withdraw(GameClient session);

    /// <summary>Offers waiting requests to the helpers who are free now.</summary>
    void OfferWaiting();
}

public sealed class HelpService(IHelperRoster roster, IHelpCaseStore store, ISettingsManager settings, IWordFilterManager wordFilter,
    IModeratorTicketService tickets, IAchievementManager achievements, IUserMaintenanceService currencies, TimeProvider clock,
    ILogger<HelpService> logger) : IHelpService, IStartable, IDisposable
{
    private const int MinDescriptionLength = 15;
    private const int MaxDescriptionLength = 255;
    private const int MaxMessageLength = 150;
    private static readonly TimeSpan TickInterval = TimeSpan.FromSeconds(1);

    private readonly Dictionary<int, HelpCase> _cases = [];
    private readonly List<HelpCase> _waiting = [];
    private readonly Dictionary<int, DateTimeOffset> _askedAt = [];
    private readonly List<Action> _effects = [];
    private ITimer? _timer;

    public int StartOrder => 80;

    /// <summary>Keeps database work off the packet threads and the timer.</summary>
    internal Action<Action> Background { get; set; } = work => Task.Run(work);

    public Task Start()
    {
        _timer = clock.CreateTimer(_ => Tick(), null, TickInterval, TickInterval);

        return Task.CompletedTask;
    }

    public void Dispose() => _timer?.Dispose();

    public PendingHelpTicket? PendingTicket(GameClient session)
    {
        lock (roster.Gate) {
            return Find(session) is ({ Phase: not HelpPhase.Ended } help, var member) ? Describe(help, member) : null;
        }
    }

    public void Ask(GameClient session, int type, string description) => Act(now =>
    {
        var config = HelperSettings.Read(settings);
        var userId = session.GetHabbo().Id;

        if (!config.IsEnabled) {
            session.Send(new GuideSessionErrorComposer(HelpError.NobodyHelps));

            return;
        }

        if (Find(session) is var (open, member)) {
            if (open.Phase != HelpPhase.Ended) {
                session.Send(new GuideSessionDetachedComposer());
                session.Send(new GuideReportingStatusComposer(GuideReportingStatus.Pending, Describe(open, member)));

                return;
            }

            Close(open, member, null, now);
        }

        if (roster.IsBusy(userId) || ReadRequest(type, description) is not { } request) {
            session.Send(new GuideSessionErrorComposer(HelpError.General));

            return;
        }

        if (_askedAt.TryGetValue(userId, out var askedAt) && now - askedAt < config.RequestCooldown) {
            session.Send(new GuideSessionDetachedComposer());
            session.Send(new GuideReportingStatusComposer(GuideReportingStatus.TooSoon));

            return;
        }

        var help = new HelpCase(session, request.Type, request.Description, now);

        if (Candidates(help).Count == 0) {
            session.Send(new GuideSessionErrorComposer(HelpError.NobodyHelps));

            return;
        }

        _askedAt[userId] = now;
        roster.Occupy(userId);
        _cases[userId] = help;
        _waiting.Add(help);
        var wait = config.AnswerTime * _waiting.Count;
        session.Send(new GuideSessionAttachedComposer(false, help.Type, help.Description, Seconds(wait)));
        OfferWaiting(config, now);
    });

    public void Cancel(GameClient session) => Act(now =>
    {
        if (Find(session) is not var (help, member) || member != help.Requester) {
            session.Send(new GuideSessionDetachedComposer());

            return;
        }

        if (help.Phase is HelpPhase.Waiting or HelpPhase.Offered) {
            session.Send(new GuideSessionDetachedComposer());
            Drop(help, now);
        }
        else if (help.Phase == HelpPhase.Running) {
            Finish(help, HelpEnd.ByRequester, now);
        }
    });

    public void Decide(GameClient session, bool isAccepted) => Act(now =>
    {
        if (Find(session) is not var (help, member) || member != help.Helper) {
            session.Send(new GuideSessionDetachedComposer());

            return;
        }

        if (help.Phase != HelpPhase.Offered) {
            return;
        }

        if (!isAccepted) {
            Refuse(help, now);

            return;
        }

        (help.Phase, help.StartedAt) = (HelpPhase.Running, now);
        var started = new GuideSessionStartedComposer(help.Requester.Party, member.Party);
        help.Requester.Session.Send(started);
        session.Send(started);
        Count(help.Requester, "ACH_GuideRequester");
    });

    public void Say(GameClient session, string message) => Act(now =>
    {
        if (Running(session) is not var (help, member)) {
            return;
        }

        if (member.Habbo.TimeMuted > 0) {
            session.Send(new MutedComposer(member.Habbo.TimeMuted));

            return;
        }

        if (Clean(message, MaxMessageLength) is not { } text || !member.TryCountLine(now)) {
            return;
        }

        help.Keep(new(member.Id, member.Habbo.Username, text, now));
        var line = new GuideSessionMessageComposer(text, member.Id);
        help.Requester.Session.Send(line);
        help.Helper!.Session.Send(line);
    });

    public void SetTyping(GameClient session, bool isTyping) => Act(_ =>
    {
        if (Running(session) is var (help, member)) {
            help.PartnerOf(member)?.Session.Send(new GuideSessionPartnerIsTypingComposer(isTyping));
        }
    });

    public void ShowRequesterRoom(GameClient session) => Act(_ =>
    {
        if (Running(session) is var (help, member) && member == help.Helper) {
            session.Send(new GuideSessionRequesterRoomComposer(help.Requester.Habbo.CurrentRoom?.Id ?? 0));
        }
    });

    public void InviteRequester(GameClient session) => Act(_ =>
    {
        if (Running(session) is not var (help, member) || member != help.Helper) {
            return;
        }

        var room = member.Habbo.CurrentRoom;
        var invitation = new GuideSessionInvitedToGuideRoomComposer(room?.Id ?? 0, room?.Name ?? string.Empty);
        session.Send(invitation);

        if (room != null) {
            help.Requester.Session.Send(invitation);
        }
    });

    public void Resolve(GameClient session) => Act(now =>
    {
        if (Running(session) is var (help, member)) {
            Finish(help, member == help.Requester ? HelpEnd.ByRequester : HelpEnd.ByHelper, now);
        }
    });

    public void Report(GameClient session, string message) => Act(now =>
    {
        if (Find(session) is not ({ Phase: HelpPhase.Running or HelpPhase.Ended } help, var member) || Clean(message, MaxDescriptionLength, isFiltered: false) is not { } text) {
            return;
        }

        var partner = help.PartnerOf(member)!;
        help.IsReported = true;
        var ticket = new ForwardTicketRequest(member.Habbo, partner.Id, partner.Habbo.Username, ModerationTopic.Bullying, text, member.Habbo.CurrentRoom?.Id ?? 0,
            [$"{help.Requester.Habbo.Username}: {help.Description}", .. help.Messages.Select(line => $"{line.Name}: {line.Text}")]);
        _effects.Add(() => tickets.Forward(ticket));

        if (help.Phase == HelpPhase.Running) {
            End(help, member == help.Requester ? HelpEnd.ByRequester : HelpEnd.ByHelper, now);
            partner.Session.Send(new GuideSessionEndedComposer(help.End));
        }

        session.Send(new GuideSessionDetachedComposer());
        Close(help, member, null, now);
    });

    public void CloseWithFeedback(GameClient session, bool isHelpful) => Act(now =>
    {
        if (Find(session) is not ({ Phase: HelpPhase.Ended } help, var member)) {
            return;
        }

        session.Send(new GuideSessionDetachedComposer());
        Close(help, member, member == help.Requester && help.End != HelpEnd.Interrupted ? isHelpful : null, now);
        OfferWaiting(HelperSettings.Read(settings), now);
    });

    public bool Withdraw(GameClient session)
    {
        var isFree = true;
        Act(now =>
        {
            if (Find(session) is not var (help, member) || member != help.Helper) {
                return;
            }

            if (help.Phase == HelpPhase.Offered) {
                Refuse(help, now);
            }
            else {
                isFree = false;
            }
        });

        return isFree;
    }

    public void OfferWaiting() => Act(now => OfferWaiting(HelperSettings.Read(settings), now));

    private void Tick()
    {
        try {
            Act(now =>
            {
                var config = HelperSettings.Read(settings);

                foreach (var help in _cases.Values.Where(help => help.Phase == HelpPhase.Offered && now >= help.OfferedUntil).Distinct().ToArray()) {
                    Refuse(help, now);
                }

                foreach (var help in _waiting.Where(help => now - help.AskedAt >= config.QueueTime).ToArray()) {
                    Fail(help, now);
                }

                OfferWaiting(config, now);

                foreach (var (userId, askedAt) in _askedAt) {
                    if (now - askedAt >= config.RequestCooldown) {
                        _askedAt.Remove(userId);
                    }
                }
            });
        }
        catch (Exception exception) {
            logger.LogError(exception, "Could not advance the help requests");
        }
    }

    /// <summary>Runs one step under the gate, and the database work of the step after it.</summary>
    private void Act(Action<DateTimeOffset> step)
    {
        Action[] effects;

        lock (roster.Gate) {
            var now = clock.GetUtcNow();
            RemoveTheGone(now);
            step(now);
            effects = [.. _effects];
            _effects.Clear();
        }

        if (effects.Length > 0) {
            Background(() => Run(effects));
        }
    }

    private void Run(Action[] effects)
    {
        foreach (var effect in effects) {
            try {
                effect();
            }
            catch (Exception exception) {
                logger.LogError(exception, "Could not finish the work of a help request");
            }
        }
    }

    private void RemoveTheGone(DateTimeOffset now)
    {
        foreach (var (userId, help) in _cases.ToArray()) {
            // An earlier step of this loop can have moved the case to another helper.
            if (_cases.GetValueOrDefault(userId) != help) {
                continue;
            }

            var member = help.Requester.Id == userId ? help.Requester : help.Helper!;

            if (!member.Habbo.AccessClosed) {
                continue;
            }

            if (help.Phase == HelpPhase.Offered && member == help.Helper) {
                Refuse(help, now);
            }
            else if (help.Phase is HelpPhase.Waiting or HelpPhase.Offered) {
                Drop(help, now);
            }
            else {
                if (help.Phase == HelpPhase.Running) {
                    End(help, HelpEnd.Interrupted, now);
                    // The player may send the same request again at once.
                    _askedAt.Remove(help.Requester.Id);
                    help.PartnerOf(member)!.Session.Send(new GuideSessionEndedComposer(help.End));
                }

                Close(help, member, null, now);
            }
        }
    }

    private void OfferWaiting(HelperSettings config, DateTimeOffset now)
    {
        foreach (var help in _waiting.ToArray()) {
            var candidates = Candidates(help);

            if (candidates.Count == 0) {
                Fail(help, now);
            }
            else if (candidates.FirstOrDefault(helper => !roster.IsBusy(helper.Habbo.Id)) is { } helper) {
                _waiting.Remove(help);
                roster.Occupy(helper.Habbo.Id);
                _cases[helper.Habbo.Id] = help;
                (help.Phase, help.Helper, help.OfferedUntil) = (HelpPhase.Offered, new(helper.Session), now + config.AnswerTime);
                helper.Session.Send(new GuideSessionAttachedComposer(true, help.Type, help.Description, Seconds(config.AnswerTime)));
            }
        }
    }

    private List<HelperOnDuty> Candidates(HelpCase help)
    {
        var requester = help.Requester.Habbo;

        return [.. roster.OnDuty(help.Duty).Where(helper => helper.Habbo is { AccessClosed: false, Id: var id } && id != requester.Id && !help.Refused.Contains(id)
            && !requester.Blocks.Blocked.Contains(id) && !requester.Blocks.BlockedBy.Contains(id))];
    }

    private void Refuse(HelpCase help, DateTimeOffset now)
    {
        var helper = help.Helper!;
        helper.Session.Send(new GuideSessionDetachedComposer());
        help.Refused.Add(helper.Id);
        Forget(helper, now);
        (help.Phase, help.Helper) = (HelpPhase.Waiting, null);
        // The request keeps its place in the queue.
        var place = _waiting.FindIndex(other => other.AskedAt > help.AskedAt);
        _waiting.Insert(place < 0 ? _waiting.Count : place, help);
        OfferWaiting(HelperSettings.Read(settings), now);
    }

    private void Fail(HelpCase help, DateTimeOffset now)
    {
        help.Requester.Session.Send(new GuideSessionErrorComposer(HelpError.NobodyHelps));
        Drop(help, now);
    }

    /// <summary>Ends a request that never became a session.</summary>
    private void Drop(HelpCase help, DateTimeOffset now)
    {
        _waiting.Remove(help);
        help.Phase = HelpPhase.Ended;
        Forget(help.Requester, now);

        if (help.Helper is { } helper) {
            helper.Session.Send(new GuideSessionDetachedComposer());
            Forget(helper, now);
        }
    }

    private void Finish(HelpCase help, HelpEnd end, DateTimeOffset now)
    {
        End(help, end, now);
        help.Requester.Session.Send(new GuideSessionEndedComposer(end));
        help.Helper!.Session.Send(new GuideSessionEndedComposer(end));
    }

    private void End(HelpCase help, HelpEnd end, DateTimeOffset now)
    {
        (help.Phase, help.End, help.EndedAt) = (HelpPhase.Ended, end, now);
        var helper = help.Helper!;

        if (help.Type == HelpRequestType.Help) {
            if (help.Messages.Any(message => message.UserId == helper.Id)) {
                Count(helper, "ACH_GuideRequestHandler");
            }

            return;
        }

        var minutes = (int)(now - help.StartedAt).TotalMinutes;

        if (minutes > 0) {
            Count(helper, "ACH_GuideTourGiver", minutes);
            Count(help.Requester, "ACH_GuideTourTaker", minutes);
        }
    }

    /// <summary>Frees one of the players of an ended session. The case is saved when the player who asked is done.</summary>
    private void Close(HelpCase help, HelpMember member, bool? isHelpful, DateTimeOffset now)
    {
        if (member.IsDone) {
            return;
        }

        member.IsDone = true;
        Forget(member, now);

        if (member != help.Requester) {
            return;
        }

        var helper = help.Helper!;

        if (isHelpful != null) {
            Count(help.Requester, "ACH_GuideFeedbackGiver");
        }

        if (isHelpful == true) {
            Count(helper, "ACH_GuideRecommendation");
        }

        var config = HelperSettings.Read(settings);
        var closed = new ClosedHelpCase(help.Type, help.Requester.Id, helper.Id, help.Description, help.AskedAt, help.StartedAt, help.EndedAt, help.End, isHelpful,
            help.IsReported, [.. help.Messages]);
        _effects.Add(() =>
        {
            var hasReward = config.RewardAmount > 0;

            if (store.Save(closed, hasReward ? config.RewardDailyLimit : 0) && hasReward) {
                currencies.GiveCurrency(closed.HelperId, config.RewardType, config.RewardAmount).GetAwaiter().GetResult();
            }
        });
    }

    private void Forget(HelpMember member, DateTimeOffset now)
    {
        _cases.Remove(member.Id);
        roster.Release(member.Id, now);
    }

    private void Count(HelpMember member, string achievement, int progress = 1) =>
        _effects.Add(() => achievements.ProgressAchievement(member.Session, achievement, progress));

    private (HelpCase Help, HelpMember Member)? Find(GameClient session)
    {
        if (!_cases.TryGetValue(session.GetHabbo().Id, out var help)) {
            return null;
        }

        return (help, help.Requester.Id == session.GetHabbo().Id ? help.Requester : help.Helper!);
    }

    private (HelpCase Help, HelpMember Member)? Running(GameClient session) =>
        Find(session) is { Help.Phase: HelpPhase.Running } found ? found : null;

    private PendingHelpTicket Describe(HelpCase help, HelpMember member)
    {
        var partner = help.PartnerOf(member)?.Party;
        var isAccepted = help.Phase == HelpPhase.Running || member != help.Requester;

        return new(help.Type, (int)(clock.GetUtcNow() - help.AskedAt).TotalSeconds, member != help.Requester, isAccepted ? partner?.Name ?? "" : "",
            isAccepted ? partner?.Figure ?? "" : "", help.Description);
    }

    private (HelpRequestType Type, string Description)? ReadRequest(int type, string description)
    {
        if (type is not ((int)HelpRequestType.NewPlayerTour or (int)HelpRequestType.Help or (int)HelpRequestType.Tour)) {
            return null;
        }

        var text = Clean(description, MaxDescriptionLength);

        return (HelpRequestType)type == HelpRequestType.Help && !(text?.Length >= MinDescriptionLength) ? null : ((HelpRequestType)type, text ?? string.Empty);
    }

    private string? Clean(string text, int maxLength, bool isFiltered = true)
    {
        text = StringCharFilter.Escape(text).Trim();

        if (isFiltered) {
            if (wordFilter.CheckBannedWords(text)) {
                return null;
            }

            text = wordFilter.CheckMessage(text);
        }

        return text.Length == 0 ? null : text.Length > maxLength ? text[..maxLength] : text;
    }

    private static int Seconds(TimeSpan time) => (int)Math.Ceiling(time.TotalSeconds);
}
