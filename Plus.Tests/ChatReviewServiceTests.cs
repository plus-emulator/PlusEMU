using Plus.Communication.Packets;
using Plus.Communication.Packets.Outgoing.Help;
using Plus.Communication.Packets.Outgoing.Moderation;
using Plus.HabboHotel.Helpers;
using Plus.HabboHotel.Permissions;
using Xunit;

namespace Plus.Tests;

public sealed class ChatReviewServiceTests
{
    private const string Record = "2042-01-02-03-04-05;0;you are dumb";
    private readonly HelperHotel _hotel = new()
    {
        Chat = new("Lobby", [new(30, "you are dumb", HelperHotel.Start)], new Dictionary<int, string> { [30] = "Bully", [20] = "Victim" })
    };

    [Fact]
    public void TheVotingStartsWhenEnoughGuardiansAcceptAndTheMajorityDecides()
    {
        var guardians = Guardians(4);
        var reporter = Report();

        reporter.Receives(new SubmitBullyReportComposer(BullyReportResult.Sent));
        Assert.All(guardians, guardian => guardian.Receives(new ChatReviewSessionOfferedToGuideComposer(30)));
        Assert.Equal(1, _hotel.ChatFlushes);

        _hotel.Reviews.Decide(guardians[0].Client, true);
        _hotel.Reviews.Decide(guardians[1].Client, true);
        guardians[0].Receives();
        _hotel.Reviews.Decide(guardians[2].Client, true);
        Assert.All(guardians.Take(3), guardian => guardian.Receives(new ChatReviewSessionStartedComposer(120, Record)));
        _hotel.Pass(20);
        _hotel.Reviews.Decide(guardians[3].Client, true);
        guardians[3].Receives(new ChatReviewSessionStartedComposer(100, Record));

        _hotel.Reviews.Vote(guardians[0].Client, 1);
        guardians[0].Receives(Voting(ReviewSeatStatus.Waiting, ReviewSeatStatus.Waiting, ReviewSeatStatus.Waiting));
        guardians[1].Receives();
        _hotel.Reviews.Vote(guardians[1].Client, 0);
        guardians[0].Receives(Voting(ReviewSeatStatus.Ok, ReviewSeatStatus.Waiting, ReviewSeatStatus.Waiting));
        guardians[1].Receives(Voting(ReviewSeatStatus.Bad, ReviewSeatStatus.Waiting, ReviewSeatStatus.Waiting));
        _hotel.Reviews.Vote(guardians[2].Client, 1);
        guardians[0].Sent.Clear();
        _hotel.Reviews.Vote(guardians[3].Client, 2);

        guardians[0].Receives(new ChatReviewSessionResultsComposer(ChatVote.Bad, ChatVote.Bad, [ReviewSeatStatus.Ok, ReviewSeatStatus.Bad, ReviewSeatStatus.VeryBad]));
        guardians[3].Receives(new ChatReviewSessionResultsComposer(ChatVote.Bad, ChatVote.VeryBad, [ReviewSeatStatus.Bad, ReviewSeatStatus.Ok, ReviewSeatStatus.Bad]));
        reporter.Receives(new GuideTicketResolutionComposer(GuideTicketResolution.Bad));
        var closed = Assert.Single(_hotel.ClosedReviews);
        Assert.Equal((20, 30, 7u, Record, ChatVote.Bad), (closed.ReporterId, closed.SuspectId, closed.RoomId, closed.Record, closed.Verdict));
        Assert.Equal([(1, ChatVote.Bad), (2, ChatVote.Ok), (3, ChatVote.Bad), (4, ChatVote.VeryBad)], closed.Votes);
        Assert.Equal([1, 3, 4], _hotel.Achievements.Where(progress => progress.Group == "ACH_GuideChatReviewer").Select(progress => progress.UserId));
        Assert.Contains((20, "ACH_GuideChatReviewRequester", 1), _hotel.Achievements);
    }

    [Fact]
    public void WithoutAMuteSettingAGuiltyVerdictGoesToTheModerators()
    {
        Judge(1, 1, 1);

        Assert.Empty(_hotel.Mutes);
        var ticket = Assert.Single(_hotel.Tickets);
        Assert.Equal((20, 30, "Bully", 12, 7u), (ticket.Sender.Id, ticket.ReportedId, ticket.ReportedName, ticket.Category, ticket.RoomId));
        Assert.Equal(["Bully: you are dumb"], ticket.Chats);
    }

    [Theory]
    [InlineData(1, 300, 0)]
    [InlineData(2, 3600, 1)]
    public void TheMuteSettingsPunishTheSuspect(int vote, long seconds, int tickets)
    {
        _hotel.Settings["chat_reviews.mute_minutes_bad"] = "5";
        _hotel.Settings["chat_reviews.mute_minutes_very_bad"] = "60";
        var suspect = _hotel.Player(30, "Bully");

        Judge(vote, vote, vote);

        Assert.Equal([(30, seconds)], _hotel.Mutes);
        suspect.Receives(new MutedComposer(seconds));
        Assert.Equal(tickets, _hotel.Tickets.Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ALongerMuteStays(bool isOnline)
    {
        _hotel.Settings["chat_reviews.mute_minutes_bad"] = "5";

        if (isOnline) {
            _hotel.Player(30, "Bully").Habbo.TimeMuted = 900;
        }
        else {
            _hotel.Player(30, "Bully");
            _hotel.Clients.Online.Remove(30);
            _hotel.StoredMute = 900;
        }

        Judge(1, 1, 1);

        Assert.Empty(_hotel.Mutes);
    }

    [Fact]
    public void AnAcceptableVerdictHasNoConsequenceForTheSuspect()
    {
        _hotel.Settings["chat_reviews.mute_minutes_bad"] = "5";
        var reporter = Judge(0, 0, 1);

        Assert.Empty(_hotel.Mutes);
        Assert.Empty(_hotel.Tickets);
        reporter.Receives(new GuideTicketResolutionComposer(GuideTicketResolution.Invalid));
    }

    [Fact]
    public void WithoutEnoughGuardiansTheCaseGoesToTheModerators()
    {
        Guardians(2);
        var reporter = Report();

        reporter.Receives(new SubmitBullyReportComposer(BullyReportResult.Sent), new GuideSessionErrorComposer(HelpError.TooFewGuardians));
        Assert.Single(_hotel.Tickets);
        Assert.Null(_hotel.Reviews.PendingTicket(reporter.Client));
    }

    [Fact]
    public void ASeatSearchesAnotherGuardianUntilNobodyIsLeft()
    {
        _hotel.Settings["chat_reviews.guardians"] = "3";
        var guardians = Guardians(4);
        var reporter = Report();
        reporter.Sent.Clear();
        guardians[3].Receives();

        _hotel.Reviews.Decide(guardians[0].Client, false);
        guardians[3].Receives(new ChatReviewSessionOfferedToGuideComposer(30));
        _hotel.Reviews.Decide(guardians[1].Client, true);
        guardians[1].Sent.Clear();
        guardians[2].Sent.Clear();
        guardians[3].Sent.Clear();
        _hotel.Pass(30);

        guardians[1].Receives(new ChatReviewSessionDetachedComposer());
        guardians[2].Receives(new ChatReviewSessionDetachedComposer());
        reporter.Receives(new GuideSessionErrorComposer(HelpError.TooFewGuardians));
        Assert.Single(_hotel.Tickets);
        Assert.All(guardians, guardian => Assert.False(_hotel.Roster.IsBusy(guardian.Habbo.Id)));
    }

    [Fact]
    public void TheVotingEndsAtItsTimeAndTooFewVotesGoToTheModerators()
    {
        var guardians = Guardians(3);
        var reporter = Report();
        Accept(guardians);
        reporter.Sent.Clear();
        _hotel.Reviews.Vote(guardians[0].Client, 1);
        guardians[0].Sent.Clear();

        _hotel.Pass(120);

        guardians[0].Receives(new ChatReviewSessionResultsComposer(ChatVote.None, ChatVote.Bad, [ReviewSeatStatus.Refused, ReviewSeatStatus.Refused]));
        guardians[1].Receives(new ChatReviewSessionDetachedComposer());
        reporter.Receives(new GuideSessionErrorComposer(HelpError.TooFewVotes));
        Assert.Equal(ChatVote.None, Assert.Single(_hotel.ClosedReviews).Verdict);
        Assert.Single(_hotel.Tickets);
    }

    [Fact]
    public void AGuardianVotesOnceAndOnlyWithAKnownVote()
    {
        var guardians = Guardians(3);
        Report();
        _hotel.Reviews.Decide(guardians[0].Client, true);
        guardians[0].Sent.Clear();
        _hotel.Reviews.Vote(guardians[0].Client, 1);
        guardians[0].Receives();
        Accept(guardians);

        _hotel.Reviews.Vote(guardians[0].Client, 3);
        _hotel.Reviews.Vote(guardians[0].Client, -1);
        guardians[0].Receives();
        _hotel.Reviews.Vote(guardians[0].Client, 1);
        _hotel.Reviews.Vote(guardians[0].Client, 0);
        guardians[0].Receives(Voting(ReviewSeatStatus.Waiting, ReviewSeatStatus.Waiting));
    }

    [Fact]
    public void AGuardianWhoLeavesAfterTheVoteKeepsTheVoteAndIsFreeAgain()
    {
        var guardians = Guardians(3);
        Report();
        Accept(guardians);
        _hotel.Reviews.Vote(guardians[0].Client, 1);
        guardians[0].Sent.Clear();
        _hotel.Reviews.Leave(guardians[0].Client);
        Assert.False(_hotel.Roster.IsBusy(1));
        _hotel.Reviews.Vote(guardians[1].Client, 1);
        _hotel.Reviews.Vote(guardians[2].Client, 1);

        guardians[0].Receives();
        Assert.Equal(ChatVote.Bad, Assert.Single(_hotel.ClosedReviews).Verdict);
        Assert.True(_hotel.Roster.IsBusy(2));
        _hotel.Reviews.Leave(guardians[1].Client);
        Assert.False(_hotel.Roster.IsBusy(2));
    }

    [Fact]
    public void ALostGuardianFreesTheSeat()
    {
        var guardians = Guardians(3);
        var spare = _hotel.Helper(9, "Spare");
        _hotel.Duty.Update(spare.Client, false, HelperDuties.None);
        Report();
        Accept(guardians);
        _hotel.Duty.Update(spare.Client, true, HelperDuties.ChatReviews);
        spare.Sent.Clear();

        guardians[2].Disconnect();
        _hotel.Pass(1);

        spare.Receives(new ChatReviewSessionOfferedToGuideComposer(30));
    }

    [Fact]
    public void TheReporterAndTheSuspectAreNeverGuardiansOfTheCase()
    {
        var guardians = Guardians(3);
        var suspect = _hotel.Helper(30, "Bully");
        var reporter = _hotel.Helper(20, "Victim");

        _hotel.Reviews.Submit(reporter.Client, 30, 7);

        suspect.Receives();
        reporter.Receives(new SubmitBullyReportComposer(BullyReportResult.Sent));
        guardians[0].Receives(new ChatReviewSessionOfferedToGuideComposer(30));
    }

    [Fact]
    public void AnOpenReportIsShownAndASecondOneIsRefused()
    {
        Guardians(3);
        var reporter = Report();
        _hotel.Player(31, "Stranger");
        reporter.Sent.Clear();
        _hotel.Pass(3);

        Assert.Equal(new(HelpRequestType.BullyReport, 3, false, "Bully", "look-Bully", "", "Lobby"), _hotel.Reviews.PendingTicket(reporter.Client));
        _hotel.Reviews.Submit(reporter.Client, 31, 7);
        reporter.Receives(new GuideReportingStatusComposer(GuideReportingStatus.Pending, new(HelpRequestType.BullyReport, 3, false, "Bully", "look-Bully", "", "Lobby")));
        var other = _hotel.Player(21, "Friend");
        _hotel.Reviews.Submit(other.Client, 30, 7);
        other.Receives(new SubmitBullyReportComposer(BullyReportResult.AlreadyReported));
    }

    [Fact]
    public void AReportNeedsTimeChatAndAGoodHistory()
    {
        var reporter = _hotel.Player(20, "Victim");
        _hotel.Player(30, "Bully");
        _hotel.Chat = null;
        _hotel.Reviews.Submit(reporter.Client, 30, 7);
        reporter.Receives(new SubmitBullyReportComposer(BullyReportResult.NoChat));

        _hotel.Chat = new("Lobby", [new(20, "hello", HelperHotel.Start)], new Dictionary<int, string>());
        _hotel.Reviews.Submit(reporter.Client, 30, 7);
        reporter.Receives(new SubmitBullyReportComposer(BullyReportResult.NoChat));

        _hotel.Chat = new("Lobby", [new(30, "hello", HelperHotel.Start)], new Dictionary<int, string>());
        _hotel.HasInvalidReports = true;
        _hotel.Reviews.Submit(reporter.Client, 30, 7);
        reporter.Receives(new SubmitBullyReportComposer(BullyReportResult.Blocked));

        _hotel.HasInvalidReports = false;
        _hotel.Reviews.Submit(reporter.Client, 30, 7);
        reporter.Sent.Clear();
        _hotel.Reviews.Submit(reporter.Client, 30, 7);
        reporter.Receives(new GuideReportingStatusComposer(GuideReportingStatus.TooSoon));
    }

    [Fact]
    public void StaffAndUnknownPlayersCannotBeReported()
    {
        Guardians(3);
        _hotel.Player(30, "Staff", PermissionKeys.ModerationTool);
        var reporter = _hotel.Player(20, "Victim");

        _hotel.Reviews.Submit(reporter.Client, 20, 7);
        _hotel.Reviews.Submit(reporter.Client, 99, 7);
        reporter.Receives();
        _hotel.Reviews.Submit(reporter.Client, 30, 7);
        Assert.Single(reporter.Sent);
        Assert.Null(_hotel.Reviews.PendingTicket(reporter.Client));
    }

    [Fact]
    public void WithoutChatReviewsAReportTakesTheOldWay()
    {
        _hotel.Settings["chat_reviews.enabled"] = "0";
        Guardians(3);
        var reporter = Report();

        reporter.Receives();
        Assert.Equal([30], _hotel.RoomReports);
    }

    private static ChatReviewSessionVotingStatusComposer Voting(params ReviewSeatStatus[] others) => new(others);

    private HelperPlayer[] Guardians(int count) => [.. Enumerable.Range(1, count).Select(id => _hotel.Helper(id, "Guardian" + id))];

    private HelperPlayer Report()
    {
        var reporter = _hotel.Player(20, "Victim");

        if (!_hotel.Players.ContainsKey(30)) {
            _hotel.Player(30, "Bully");
        }

        _hotel.Reviews.Submit(reporter.Client, 30, 7);

        return reporter;
    }

    private void Accept(IEnumerable<HelperPlayer> guardians)
    {
        foreach (var guardian in guardians) {
            _hotel.Reviews.Decide(guardian.Client, true);
            guardian.Sent.Clear();
        }

        foreach (var guardian in _hotel.Players.Values.Where(player => player.Habbo.Id < 10)) {
            guardian.Sent.Clear();
        }
    }

    private HelperPlayer Judge(params int[] votes)
    {
        var guardians = Guardians(votes.Length);
        var reporter = Report();
        Accept(guardians);
        reporter.Sent.Clear();

        foreach (var (guardian, vote) in guardians.Zip(votes)) {
            _hotel.Reviews.Vote(guardian.Client, vote);
        }

        return reporter;
    }
}
