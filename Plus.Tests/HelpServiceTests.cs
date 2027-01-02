using System.Runtime.CompilerServices;
using Plus.Communication.Packets;
using Plus.Communication.Packets.Outgoing.Help;
using Plus.Communication.Packets.Outgoing.Moderation;
using Plus.HabboHotel.Helpers;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Users.Blocks;
using Xunit;

namespace Plus.Tests;

public sealed class HelpServiceTests
{
    private const string Question = "How do I move my furni around?";
    private readonly HelperHotel _hotel = new();

    [Fact]
    public void ARequestGoesToTheHelperWhoIsFreeForTheLongestTimeAndStartsWhenTheHelperAccepts()
    {
        var first = _hotel.Helper(1, "First");
        _hotel.Pass(5);
        var second = _hotel.Helper(2, "Second");
        var asker = Ask(10, "Asker");

        asker.Receives(new GuideSessionAttachedComposer(false, HelpRequestType.Help, Question, 30));
        first.Receives(new GuideSessionAttachedComposer(true, HelpRequestType.Help, Question, 30));
        second.Receives();

        _hotel.Help.Decide(first.Client, true);

        asker.Receives(new GuideSessionStartedComposer(asker.Party, first.Party));
        first.Receives(new GuideSessionStartedComposer(asker.Party, first.Party));
        Assert.Contains((10, "ACH_GuideRequester", 1), _hotel.Achievements);
    }

    [Theory]
    [InlineData(HelpRequestType.NewPlayerTour)]
    [InlineData(HelpRequestType.Tour)]
    public void ATourGoesOnlyToHelpersWhoTakeTours(HelpRequestType type)
    {
        var helper = _hotel.Helper(1, "Helper");
        _hotel.Duty.Update(helper.Client, true, HelperDuties.Help);
        helper.Sent.Clear();
        var asker = _hotel.Player(10, "Asker");

        _hotel.Help.Ask(asker.Client, (int)type, "Show me around");
        asker.Receives(new GuideSessionErrorComposer(HelpError.NobodyHelps));

        _hotel.Pass(60);
        _hotel.Duty.Update(helper.Client, true, HelperDuties.Tours);
        helper.Sent.Clear();
        _hotel.Help.Ask(asker.Client, (int)type, "Show me around");
        helper.Receives(new GuideSessionAttachedComposer(true, type, "Show me around", 30));
    }

    [Fact]
    public void ARefusalAndAMissingAnswerBothPassTheRequestOnUntilNobodyIsLeft()
    {
        var first = _hotel.Helper(1, "First");
        var second = _hotel.Helper(2, "Second");
        var asker = Ask(10, "Asker");
        asker.Sent.Clear();
        first.Sent.Clear();

        _hotel.Help.Decide(first.Client, false);
        first.Receives(new GuideSessionDetachedComposer());
        second.Receives(new GuideSessionAttachedComposer(true, HelpRequestType.Help, Question, 30));
        asker.Receives();

        _hotel.Pass(30);
        second.Receives(new GuideSessionDetachedComposer());
        first.Receives();
        asker.Receives(new GuideSessionErrorComposer(HelpError.NobodyHelps));

        _hotel.Help.Decide(second.Client, true);
        second.Receives(new GuideSessionDetachedComposer());
        asker.Receives();
    }

    [Fact]
    public void ARequestWaitsForABusyHelperAndEndsAfterTheWaitingTime()
    {
        var helper = _hotel.Helper(1, "Helper");
        StartSession(Ask(10, "Busy"), helper);
        var patient = Ask(11, "Patient");
        var late = Ask(12, "Late");
        patient.Receives(new GuideSessionAttachedComposer(false, HelpRequestType.Help, Question, 30));
        late.Receives(new GuideSessionAttachedComposer(false, HelpRequestType.Help, Question, 60));
        helper.Sent.Clear();

        _hotel.Help.Resolve(helper.Client);
        _hotel.Help.CloseWithFeedback(helper.Client, true);
        helper.Receives(new GuideSessionEndedComposer(HelpEnd.ByHelper), new GuideSessionDetachedComposer(),
            new GuideSessionAttachedComposer(true, HelpRequestType.Help, Question, 30));
        _hotel.Help.Decide(helper.Client, true);

        _hotel.Pass(300);
        late.Receives(new GuideSessionErrorComposer(HelpError.NobodyHelps));
    }

    [Fact]
    public void AHelperNeverGetsTheOwnRequestOrOneOfABlockedPlayer()
    {
        var helper = _hotel.Helper(1, "Helper");
        _hotel.Help.Ask(helper.Client, (int)HelpRequestType.Help, Question);
        helper.Receives(new GuideSessionErrorComposer(HelpError.NobodyHelps));

        var asker = _hotel.Player(10, "Asker");
        asker.Habbo.Blocks = new PlayerBlocks([1], []);
        _hotel.Help.Ask(asker.Client, (int)HelpRequestType.Help, Question);
        asker.Receives(new GuideSessionErrorComposer(HelpError.NobodyHelps));
        helper.Receives();
    }

    [Theory]
    [InlineData(1, "too short")]
    [InlineData(1, "               ")]
    [InlineData(1, "this text has a forbidden word")]
    [InlineData(3, Question)]
    [InlineData(4, Question)]
    [InlineData(-1, Question)]
    public void AnInvalidRequestIsRefused(int type, string description)
    {
        var helper = _hotel.Helper(1, "Helper");
        var asker = _hotel.Player(10, "Asker");

        _hotel.Help.Ask(asker.Client, type, description);

        asker.Receives(new GuideSessionErrorComposer(HelpError.General));
        helper.Receives();
    }

    [Fact]
    public void TheTextIsCleanedFilteredAndCut()
    {
        var helper = _hotel.Helper(1, "Helper");
        var asker = _hotel.Player(10, "Asker");

        _hotel.Help.Ask(asker.Client, 1, "  darn\nfurni " + new string('a', 300));

        helper.Receives(new GuideSessionAttachedComposer(true, HelpRequestType.Help, ("bobba furni " + new string('a', 300))[..255], 30));
    }

    [Fact]
    public void ASecondRequestWaitsForTheCooldownAndAnOpenOneIsShown()
    {
        var helper = _hotel.Helper(1, "Helper");
        var asker = Ask(10, "Asker");
        asker.Sent.Clear();
        _hotel.Pass(4);

        _hotel.Help.Ask(asker.Client, 1, "Something else that is long");
        asker.Receives(new GuideSessionDetachedComposer(), new GuideReportingStatusComposer(GuideReportingStatus.Pending,
            new(HelpRequestType.Help, 4, false, Description: Question)));

        _hotel.Help.Cancel(asker.Client);
        helper.Sent.Clear();
        asker.Receives(new GuideSessionDetachedComposer());
        _hotel.Help.Ask(asker.Client, 1, Question);
        asker.Receives(new GuideSessionDetachedComposer(), new GuideReportingStatusComposer(GuideReportingStatus.TooSoon));
        helper.Receives();

        _hotel.Pass(56);
        _hotel.Help.Ask(asker.Client, 1, Question);
        helper.Receives(new GuideSessionAttachedComposer(true, HelpRequestType.Help, Question, 30));
    }

    [Fact]
    public void ACancelledRequestLeavesTheHelperFree()
    {
        var helper = _hotel.Helper(1, "Helper");
        var asker = Ask(10, "Asker");
        asker.Sent.Clear();
        helper.Sent.Clear();

        _hotel.Help.Cancel(asker.Client);

        asker.Receives(new GuideSessionDetachedComposer());
        helper.Receives(new GuideSessionDetachedComposer());
        Ask(11, "Other");
        helper.Receives(new GuideSessionAttachedComposer(true, HelpRequestType.Help, Question, 30));
    }

    [Fact]
    public void BothPlayersSeeEveryLineAndOnlyTheOtherOneSeesTheTyping()
    {
        var (asker, helper) = Session();

        _hotel.Help.Say(asker.Client, " hello\tdarn ");
        asker.Receives(new GuideSessionMessageComposer("hello\tbobba", 10));
        helper.Receives(new GuideSessionMessageComposer("hello\tbobba", 10));
        _hotel.Help.SetTyping(helper.Client, true);
        asker.Receives(new GuideSessionPartnerIsTypingComposer(true));
        helper.Receives();

        _hotel.Help.Say(helper.Client, "a forbidden word");
        _hotel.Help.Say(helper.Client, "  ");
        asker.Receives();
        _hotel.Help.Say(helper.Client, new string('b', 200));
        asker.Receives(new GuideSessionMessageComposer(new string('b', 150), 1));
        helper.Sent.Clear();

        helper.Habbo.TimeMuted = 60;
        _hotel.Help.Say(helper.Client, "hello");
        helper.Receives(new MutedComposer(60));
        asker.Receives();
    }

    [Fact]
    public void AFloodOfLinesStopsAtTheLimit()
    {
        var (asker, helper) = Session();

        for (var line = 0; line < 20; line++) {
            _hotel.Help.Say(asker.Client, "line " + line);
        }

        Assert.Equal(8, helper.Sent.Count);
        helper.Sent.Clear();
        _hotel.Pass(5);
        _hotel.Help.Say(asker.Client, "again");
        helper.Receives(new GuideSessionMessageComposer("again", 10));
    }

    [Fact]
    public void TheHelperVisitsTheAskerOrInvitesTheAsker()
    {
        var (asker, helper) = Session();

        _hotel.Help.ShowRequesterRoom(asker.Client);
        _hotel.Help.InviteRequester(asker.Client);
        asker.Receives();
        helper.Receives();

        _hotel.Help.ShowRequesterRoom(helper.Client);
        _hotel.Help.InviteRequester(helper.Client);
        helper.Receives(new GuideSessionRequesterRoomComposer(0), new GuideSessionInvitedToGuideRoomComposer(0, ""));
        asker.Receives();

        asker.Habbo.CurrentRoom = Room(51, "Asker's room");
        helper.Habbo.CurrentRoom = Room(52, "Helper's room");
        _hotel.Help.ShowRequesterRoom(helper.Client);
        _hotel.Help.InviteRequester(helper.Client);
        helper.Receives(new GuideSessionRequesterRoomComposer(51), new GuideSessionInvitedToGuideRoomComposer(52, "Helper's room"));
        asker.Receives(new GuideSessionInvitedToGuideRoomComposer(52, "Helper's room"));
    }

    [Fact]
    public void AClosedCaseIsKeptWithItsChatAndRating()
    {
        _hotel.Settings["helpers.reward_amount"] = "3";
        _hotel.Settings["helpers.reward_type"] = "5";
        _hotel.IsRewardEarned = true;
        var (asker, helper) = Session();
        _hotel.Help.Say(helper.Client, "Click it and choose Move.");
        asker.Sent.Clear();
        helper.Sent.Clear();
        _hotel.Pass(90);

        _hotel.Help.Resolve(asker.Client);
        asker.Receives(new GuideSessionEndedComposer(HelpEnd.ByRequester));
        helper.Receives(new GuideSessionEndedComposer(HelpEnd.ByRequester));
        Assert.Empty(_hotel.Cases);

        _hotel.Help.CloseWithFeedback(asker.Client, true);
        _hotel.Help.CloseWithFeedback(asker.Client, true);
        asker.Receives(new GuideSessionDetachedComposer());
        var saved = Assert.Single(_hotel.Cases);
        Assert.Equal((HelpRequestType.Help, 10, 1, Question, HelpEnd.ByRequester, true, false),
            (saved.Type, saved.RequesterId, saved.HelperId, saved.Description, saved.End, saved.WasHelpful, saved.IsReported));
        Assert.Equal([(1, "Click it and choose Move.")], saved.Messages.Select(message => (message.UserId, message.Text)));
        Assert.Equal(TimeSpan.FromSeconds(90), saved.EndedAt - saved.StartedAt);
        Assert.Equal([(1, 5, 3)], _hotel.Payments);
        Assert.Contains((1, "ACH_GuideRequestHandler", 1), _hotel.Achievements);
        Assert.Contains((1, "ACH_GuideRecommendation", 1), _hotel.Achievements);
        Assert.Contains((10, "ACH_GuideFeedbackGiver", 1), _hotel.Achievements);

        _hotel.Help.CloseWithFeedback(helper.Client, true);
        helper.Receives(new GuideSessionDetachedComposer());
        Assert.Single(_hotel.Cases);
    }

    [Fact]
    public void ABadRatingOrNoRewardSettingPaysNothing()
    {
        _hotel.IsRewardEarned = true;
        var (asker, _) = Session();
        _hotel.Help.Resolve(asker.Client);
        _hotel.Help.CloseWithFeedback(asker.Client, false);

        Assert.Empty(_hotel.Payments);
        Assert.False(Assert.Single(_hotel.Cases).WasHelpful);
        Assert.DoesNotContain(_hotel.Achievements, progress => progress.Group is "ACH_GuideRecommendation" or "ACH_GuideRequestHandler");
    }

    [Fact]
    public void TourMinutesCountForBothPlayers()
    {
        var helper = _hotel.Helper(1, "Helper");
        var asker = _hotel.Player(10, "Asker");
        _hotel.Help.Ask(asker.Client, 2, "Show me around");
        StartSession(asker, helper);
        _hotel.Pass(150);

        _hotel.Help.Resolve(helper.Client);

        Assert.Contains((1, "ACH_GuideTourGiver", 2), _hotel.Achievements);
        Assert.Contains((10, "ACH_GuideTourTaker", 2), _hotel.Achievements);
    }

    [Fact]
    public void ALostHelperEndsTheSessionWithoutARating()
    {
        var (asker, helper) = Session();
        helper.Disconnect();
        _hotel.Pass(1);

        asker.Receives(new GuideSessionEndedComposer(HelpEnd.Interrupted));
        _hotel.Help.CloseWithFeedback(asker.Client, false);
        asker.Receives(new GuideSessionDetachedComposer());
        Assert.Null(Assert.Single(_hotel.Cases).WasHelpful);
        Assert.Equal(default, _hotel.Roster.Counts);
    }

    [Fact]
    public void ALostAskerEndsTheSessionForTheHelper()
    {
        var (asker, helper) = Session();
        asker.Disconnect();
        _hotel.Pass(1);

        helper.Receives(new GuideSessionEndedComposer(HelpEnd.Interrupted));
        Assert.Null(Assert.Single(_hotel.Cases).WasHelpful);
        _hotel.Help.CloseWithFeedback(helper.Client, true);
        helper.Receives(new GuideSessionDetachedComposer());
        Assert.False(_hotel.Roster.IsBusy(1));
        Assert.False(_hotel.Roster.IsBusy(10));
    }

    [Fact]
    public void ALostHelperPassesAnUnansweredRequestOn()
    {
        var first = _hotel.Helper(1, "First");
        var second = _hotel.Helper(2, "Second");
        Ask(10, "Asker");

        first.Disconnect();
        _hotel.Pass(1);

        second.Receives(new GuideSessionAttachedComposer(true, HelpRequestType.Help, Question, 30));
    }

    [Fact]
    public void AReportGoesToTheModeratorsWithTheChat()
    {
        var (asker, helper) = Session();
        _hotel.Help.Say(helper.Client, "Give me your password");
        asker.Sent.Clear();
        helper.Sent.Clear();

        _hotel.Help.Report(asker.Client, "  ");
        asker.Receives();
        _hotel.Help.Report(asker.Client, "This helper asks for my password");

        asker.Receives(new GuideSessionDetachedComposer());
        helper.Receives(new GuideSessionEndedComposer(HelpEnd.ByRequester));
        var ticket = Assert.Single(_hotel.Tickets);
        Assert.Equal((10, 1, "Helper", "This helper asks for my password"), (ticket.Sender.Id, ticket.ReportedId, ticket.ReportedName, ticket.Message));
        Assert.Equal(["Asker: " + Question, "Helper: Give me your password"], ticket.Chats);
        Assert.True(Assert.Single(_hotel.Cases).IsReported);
    }

    [Fact]
    public void AHelperReportsTheAskerAlsoAfterTheEnd()
    {
        var (asker, helper) = Session();
        _hotel.Help.Resolve(asker.Client);
        asker.Sent.Clear();
        helper.Sent.Clear();

        _hotel.Help.Report(helper.Client, "Was very rude to me");

        helper.Receives(new GuideSessionDetachedComposer());
        asker.Receives();
        Assert.Equal(10, Assert.Single(_hotel.Tickets).ReportedId);
        Assert.False(_hotel.Roster.IsBusy(1));
    }

    [Fact]
    public void ThePendingTicketShowsTheRoleOfThePlayer()
    {
        var (asker, helper) = Session();
        _hotel.Pass(7);

        Assert.Equal(new(HelpRequestType.Help, 7, false, "Helper", "look-Helper", Question), _hotel.Help.PendingTicket(asker.Client));
        Assert.Equal(new(HelpRequestType.Help, 7, true, "Asker", "look-Asker", Question), _hotel.Help.PendingTicket(helper.Client));
        Assert.Null(_hotel.Help.PendingTicket(_hotel.Player(3, "Other").Client));
    }

    [Fact]
    public void TheHelpersCanBeSwitchedOff()
    {
        var helper = _hotel.Helper(1, "Helper");
        _hotel.Settings["helpers.enabled"] = "0";
        var asker = Ask(10, "Asker");

        asker.Receives(new GuideSessionErrorComposer(HelpError.NobodyHelps));
        helper.Receives();
    }

    private static Room Room(uint id, string name)
    {
        var room = (Room)RuntimeHelpers.GetUninitializedObject(typeof(Room));
        (room.Id, room.Name) = (id, name);

        return room;
    }

    private HelperPlayer Ask(int id, string name)
    {
        var asker = _hotel.Player(id, name);
        _hotel.Help.Ask(asker.Client, (int)HelpRequestType.Help, Question);

        return asker;
    }

    private (HelperPlayer Asker, HelperPlayer Helper) Session()
    {
        var helper = _hotel.Helper(1, "Helper");
        var asker = Ask(10, "Asker");
        StartSession(asker, helper);

        return (asker, helper);
    }

    private void StartSession(HelperPlayer asker, HelperPlayer helper)
    {
        _hotel.Help.Decide(helper.Client, true);
        asker.Sent.Clear();
        helper.Sent.Clear();
    }
}
