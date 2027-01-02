using Microsoft.Extensions.Logging;
using Plus.Communication.Packets;
using Plus.Communication.Packets.Outgoing.Help;
using Plus.Communication.Packets.Outgoing.Moderation;
using Plus.Core;
using Plus.Core.Settings;
using Plus.HabboHotel.Achievements;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Moderation;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Rooms.Chat.Logs;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Helpers;

/// <summary>Reports of bullying that guardians judge by the chat of the room, without the names of the players.</summary>
[Singleton]
public interface IChatReviewService
{
    /// <summary>The open report of the player, or null.</summary>
    PendingHelpTicket? PendingTicket(GameClient session);

    void Submit(GameClient reporter, int suspectId, int roomId);
    void Decide(GameClient session, bool isAccepted);
    void Vote(GameClient session, int vote);

    /// <summary>The guardian closes the review. A vote stays.</summary>
    void Leave(GameClient session);

    /// <summary>Takes back the offer a guardian did not answer. Returns false when the guardian is in a review.</summary>
    bool Withdraw(GameClient session);
}

public sealed class ChatReviewService(IHelperRoster roster, IChatReviewStore store, IChatlogManager chatlogs, ISettingsManager settings,
    IAdvertisingReportService roomReports, IGameClientManager clients, IModeratorUserLookup users, IAccessControl access,
    IModeratorTicketService tickets, IModeratorActionService actions, IAchievementManager achievements, TimeProvider clock,
    ILogger<ChatReviewService> logger) : IChatReviewService, IStartable, IDisposable
{
    private static readonly TimeSpan TickInterval = TimeSpan.FromSeconds(1);

    private readonly List<ChatReview> _reviews = [];
    private readonly Dictionary<int, (ChatReview Review, ReviewSeat Seat)> _seats = [];
    private readonly Dictionary<int, DateTimeOffset> _reportedAt = [];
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
            var userId = session.GetHabbo().Id;

            if (_seats.TryGetValue(userId, out var place) && !place.Review.IsClosed) {
                return new(HelpRequestType.BullyReport, Age(place.Review), true);
            }

            return _reviews.Find(review => review.Reporter.Id == userId) is { } own ? Describe(own) : null;
        }
    }

    public void Submit(GameClient reporter, int suspectId, int roomId)
    {
        var config = ChatReviewSettings.Read(settings);
        var habbo = reporter.GetHabbo();

        if (!config.IsEnabled) {
            roomReports.Submit(reporter, suspectId);

            return;
        }

        if (suspectId == habbo.Id || users.GetUsername(suspectId) is not { } suspectName) {
            return;
        }

        if (access.Can(suspectId, PermissionKeys.ModerationTool)) {
            reporter.SendNotification("Sorry, you cannot report staff members via this tool.");

            return;
        }

        var now = clock.GetUtcNow();

        if (RefuseNow(reporter, suspectId, config, now)) {
            return;
        }

        if (habbo.AdvertisingReportedBlocked || store.HasOnlyInvalidReports(habbo.Id, config.InvalidReports, now - config.InvalidReportsTime)) {
            reporter.Send(new SubmitBullyReportComposer(BullyReportResult.Blocked));

            return;
        }

        var room = roomId > 0 ? (uint)roomId : habbo.CurrentRoom?.Id ?? 0;
        chatlogs.FlushAndSave();
        var chat = room == 0 ? null : store.ReadChat(habbo.Id, suspectId, room, now - config.RecordTime, config.RecordLines);

        if (chat == null || ChatReviewRecord.Write(chat.Lines, suspectId, [.. chat.Names.Values]) is not { } record) {
            reporter.Send(new SubmitBullyReportComposer(BullyReportResult.NoChat));

            return;
        }

        Act(_ =>
        {
            if (RefuseNow(reporter, suspectId, config, now)) {
                return;
            }

            _reportedAt[habbo.Id] = now;
            reporter.Send(new SubmitBullyReportComposer(BullyReportResult.Sent));
            var free = roster.OnDuty(HelperDuties.ChatReviews).Count(guardian => IsFree(guardian) && guardian.Habbo.Id != habbo.Id && guardian.Habbo.Id != suspectId);
            var review = new ChatReview(habbo, suspectId, suspectName, room, chat, record, Math.Min(config.Guardians, free), now);
            _reviews.Add(review);
            Advance(review, config, now);
        });
    }

    public void Decide(GameClient session, bool isAccepted) => Act(now =>
    {
        if (!_seats.TryGetValue(session.GetHabbo().Id, out var place)) {
            session.Send(new ChatReviewSessionDetachedComposer());

            return;
        }

        var (review, seat) = place;

        if (seat.Phase != SeatPhase.Offered) {
            return;
        }

        var config = ChatReviewSettings.Read(settings);

        if (!isAccepted) {
            Vacate(seat, now);
            Advance(review, config, now);

            return;
        }

        seat.Phase = SeatPhase.Accepted;

        if (review.VotingUntil is { } until) {
            session.Send(new ChatReviewSessionStartedComposer(Seconds(until - now), review.Record));
        }
        else if (review.Count(SeatPhase.Accepted) >= config.VotesNeeded) {
            review.VotingUntil = now + config.VotingTime;
            SendToSeats(review, SeatPhase.Accepted, _ => new ChatReviewSessionStartedComposer(Seconds(config.VotingTime), review.Record));
        }

        ShowProgress(review);
    });

    public void Vote(GameClient session, int vote) => Act(now =>
    {
        if (vote is < (int)ChatVote.Ok or > (int)ChatVote.VeryBad || !_seats.TryGetValue(session.GetHabbo().Id, out var place) ||
            place is not { Seat.Phase: SeatPhase.Accepted, Review.VotingUntil: not null }) {
            return;
        }

        (place.Seat.Phase, place.Seat.Vote, place.Seat.IsWatching) = (SeatPhase.Voted, (ChatVote)vote, true);
        Advance(place.Review, ChatReviewSettings.Read(settings), now);

        if (!place.Review.IsClosed) {
            ShowProgress(place.Review);
        }
    });

    public void Leave(GameClient session) => Act(now =>
    {
        if (!_seats.TryGetValue(session.GetHabbo().Id, out var place)) {
            return;
        }

        Abandon(place.Review, place.Seat, now);
    });

    public bool Withdraw(GameClient session)
    {
        var isFree = true;
        Act(now =>
        {
            if (!_seats.TryGetValue(session.GetHabbo().Id, out var place) || place.Review.IsClosed) {
                return;
            }

            if (place.Seat.Phase == SeatPhase.Offered) {
                session.Send(new ChatReviewSessionDetachedComposer());
                Abandon(place.Review, place.Seat, now);
            }
            else {
                isFree = false;
            }
        });

        return isFree;
    }

    private void Tick()
    {
        try {
            Act(now =>
            {
                var config = ChatReviewSettings.Read(settings);

                foreach (var review in _reviews.ToArray()) {
                    foreach (var seat in review.Seats.Where(seat => seat.Phase == SeatPhase.Offered && now >= seat.OfferedUntil)) {
                        seat.Session!.Send(new ChatReviewSessionDetachedComposer());
                        Vacate(seat, now);
                    }

                    Advance(review, config, now);
                }

                foreach (var (userId, reportedAt) in _reportedAt) {
                    if (now - reportedAt >= config.ReportCooldown) {
                        _reportedAt.Remove(userId);
                    }
                }
            });
        }
        catch (Exception exception) {
            logger.LogError(exception, "Could not advance the chat reviews");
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
                logger.LogError(exception, "Could not finish the work of a chat review");
            }
        }
    }

    private void RemoveTheGone(DateTimeOffset now)
    {
        foreach (var (review, seat) in _seats.Values.Where(place => place.Seat.Guardian!.AccessClosed).ToArray()) {
            Abandon(review, seat, now);
        }
    }

    /// <summary>A guardian goes away. A vote stays, any other seat searches a new guardian.</summary>
    private void Abandon(ChatReview review, ReviewSeat seat, DateTimeOffset now)
    {
        if (seat.Phase == SeatPhase.Voted) {
            seat.IsWatching = false;
            Free(seat.Guardian!.Id, now);

            return;
        }

        Vacate(seat, now);
        Advance(review, ChatReviewSettings.Read(settings), now);
    }

    /// <summary>Answers a report that can not start now. Returns false when it can.</summary>
    private bool RefuseNow(GameClient reporter, int suspectId, ChatReviewSettings config, DateTimeOffset now)
    {
        var habbo = reporter.GetHabbo();

        lock (roster.Gate) {
            if (_reviews.Find(review => review.Reporter.Id == habbo.Id) is { } own) {
                reporter.Send(new GuideReportingStatusComposer(GuideReportingStatus.Pending, Describe(own)));

                return true;
            }

            if (_reportedAt.TryGetValue(habbo.Id, out var reportedAt) && now - reportedAt < config.ReportCooldown && !habbo.Access.Can(PermissionKeys.ChatReportUnlimited)) {
                reporter.Send(new GuideReportingStatusComposer(GuideReportingStatus.TooSoon));

                return true;
            }

            if (_reviews.Exists(review => review.SuspectId == suspectId)) {
                reporter.Send(new SubmitBullyReportComposer(BullyReportResult.AlreadyReported));

                return true;
            }

            return false;
        }
    }

    /// <summary>Offers the empty seats, and closes the review when it can not get more votes or its time is over.</summary>
    private void Advance(ChatReview review, ChatReviewSettings config, DateTimeOffset now)
    {
        if (review.IsClosed) {
            return;
        }

        if (now >= review.VotingUntil) {
            Close(review, config, now);

            return;
        }

        foreach (var seat in review.Seats.Where(seat => seat.Phase == SeatPhase.Searching)) {
            Offer(review, seat, config, now);
        }

        var votes = review.Count(SeatPhase.Voted);

        if (votes + review.Count(SeatPhase.Accepted, SeatPhase.Offered) < config.VotesNeeded || votes > 0 && review.Count(SeatPhase.Accepted, SeatPhase.Offered) == 0) {
            Close(review, config, now);
        }
    }

    private void Offer(ChatReview review, ReviewSeat seat, ChatReviewSettings config, DateTimeOffset now)
    {
        if (roster.OnDuty(HelperDuties.ChatReviews).FirstOrDefault(helper => IsFree(helper) && !review.Asked.Contains(helper.Habbo.Id)) is not { } guardian) {
            return;
        }

        var id = guardian.Habbo.Id;
        review.Asked.Add(id);
        roster.Occupy(id);
        _seats[id] = (review, seat);
        (seat.Phase, seat.Session, seat.Guardian, seat.OfferedUntil) = (SeatPhase.Offered, guardian.Session, guardian.Habbo, now + config.AnswerTime);
        guardian.Session.Send(new ChatReviewSessionOfferedToGuideComposer(Seconds(config.AnswerTime)));
    }

    private bool IsFree(HelperOnDuty helper) => !helper.Habbo.AccessClosed && !roster.IsBusy(helper.Habbo.Id);

    private void Vacate(ReviewSeat seat, DateTimeOffset now)
    {
        Free(seat.Guardian!.Id, now);
        (seat.Phase, seat.Session, seat.Guardian) = (SeatPhase.Searching, null, null);
    }

    private void Free(int guardianId, DateTimeOffset now)
    {
        _seats.Remove(guardianId);
        roster.Release(guardianId, now);
    }

    private void ShowProgress(ChatReview review) => SendToSeats(review, SeatPhase.Voted, seat => new ChatReviewSessionVotingStatusComposer(review.OthersThan(seat)));

    private static void SendToSeats(ChatReview review, SeatPhase phase, Func<ReviewSeat, IServerPacket> message)
    {
        foreach (var seat in review.Seats.Where(seat => seat.Phase == phase && (phase != SeatPhase.Voted || seat.IsWatching))) {
            seat.Session!.Send(message(seat));
        }
    }

    private void Close(ChatReview review, ChatReviewSettings config, DateTimeOffset now)
    {
        review.IsClosed = true;
        _reviews.Remove(review);
        var voters = review.Seats.Where(seat => seat.Phase == SeatPhase.Voted).ToArray();
        var verdict = ChatReviewVerdict.Of([.. voters.Select(seat => seat.Vote)], config.VotesNeeded);
        SendToSeats(review, SeatPhase.Voted, seat => new ChatReviewSessionResultsComposer(verdict, seat.Vote, review.OthersThan(seat)));
        var votes = review.Seats.Where(seat => seat.Guardian != null).Select(seat => (seat.Guardian!.Id, seat.Vote)).ToArray();

        foreach (var seat in review.Seats.Where(seat => seat.Phase is SeatPhase.Offered or SeatPhase.Accepted)) {
            seat.Session!.Send(new ChatReviewSessionDetachedComposer());
            Free(seat.Guardian!.Id, now);
        }

        clients.GetClientByUserId(review.Reporter.Id)?.Send(verdict switch
        {
            ChatVote.Ok => new GuideTicketResolutionComposer(GuideTicketResolution.Invalid),
            ChatVote.Bad => new GuideTicketResolutionComposer(GuideTicketResolution.Bad),
            ChatVote.VeryBad => new GuideTicketResolutionComposer(GuideTicketResolution.VeryBad),
            _ => new GuideSessionErrorComposer(review.VotingUntil == null ? HelpError.TooFewGuardians : HelpError.TooFewVotes)
        });

        var closed = new ClosedChatReview(review.Reporter.Id, review.SuspectId, review.RoomId, review.Record, review.ReportedAt, now, verdict, votes);
        _effects.Add(() => store.Save(closed));
        _effects.Add(() => Punish(review, verdict, config));

        if (verdict == ChatVote.None) {
            return;
        }

        foreach (var seat in voters.Where(seat => ChatReviewVerdict.Agrees(seat.Vote, verdict))) {
            _effects.Add(() => achievements.ProgressAchievement(seat.Session!, "ACH_GuideChatReviewer", 1));
        }

        if (verdict != ChatVote.Ok && clients.GetClientByUserId(review.Reporter.Id) is { } reporter) {
            _effects.Add(() => achievements.ProgressAchievement(reporter, "ACH_GuideChatReviewRequester", 1));
        }
    }

    private void Punish(ChatReview review, ChatVote verdict, ChatReviewSettings config)
    {
        if (verdict == ChatVote.Ok) {
            return;
        }

        var seconds = (long)(verdict switch
        {
            ChatVote.Bad => config.MuteForBad,
            ChatVote.VeryBad => config.MuteForVeryBad,
            _ => TimeSpan.Zero
        }).TotalSeconds;

        if (seconds > 0) {
            Mute(review.SuspectId, seconds);
        }

        // The moderators look at everything the guardians could not settle, and always at the worst cases.
        if (seconds == 0 || verdict == ChatVote.VeryBad) {
            tickets.Forward(new(review.Reporter, review.SuspectId, review.SuspectName, ModerationTopic.Bullying, Summary(verdict), review.RoomId,
                [.. review.Chat.Lines.Select(line => $"{review.Chat.Names.GetValueOrDefault(line.UserId, "?")}: {line.Text}")]));
        }
    }

    private void Mute(int suspectId, long seconds)
    {
        var suspect = clients.GetClientByUserId(suspectId);

        // A longer mute of a moderator stays.
        if ((suspect?.GetHabbo().TimeMuted ?? store.ReadMute(suspectId)) >= seconds) {
            return;
        }

        actions.Mute(suspectId, seconds);
        suspect?.Send(new MutedComposer(seconds));
    }

    private static string Summary(ChatVote verdict) => verdict switch
    {
        ChatVote.Bad => "Bully report. The guardians voted: bad behaviour.",
        ChatVote.VeryBad => "Bully report. The guardians voted: very bad behaviour.",
        _ => "Bully report. The guardians gave no verdict."
    };

    private PendingHelpTicket Describe(ChatReview review) => new(HelpRequestType.BullyReport, Age(review), false, review.SuspectName,
        clients.GetClientByUserId(review.SuspectId)?.GetHabbo()?.Look ?? "", "", review.Chat.RoomName);

    private int Age(ChatReview review) => (int)(clock.GetUtcNow() - review.ReportedAt).TotalSeconds;

    private static int Seconds(TimeSpan time) => (int)Math.Ceiling(time.TotalSeconds);
}
