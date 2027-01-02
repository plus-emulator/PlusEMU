using Plus.Communication.Packets;
using Plus.Communication.Packets.Incoming;
using Plus.Communication.Packets.Incoming.Help;
using Plus.Communication.Packets.Outgoing;
using Plus.Communication.Packets.Outgoing.Help;
using Plus.HabboHotel.Helpers;
using Xunit;

namespace Plus.Tests;

public sealed class HelperWireTests
{
    private static readonly HelpParty Asker = new(10, "Asker", "hd-1");
    private static readonly HelpParty Helper = new(1, "Helper", "hd-2");

    public static TheoryData<IServerPacket, uint, object[]> Messages() => new()
    {
        { new GuideOnDutyStatusComposer(true, new(1, 2, 3)), 225, [true, 1, 2, 3] },
        { new GuideSessionAttachedComposer(true, HelpRequestType.Tour, "text", 30), 706, [true, 2, "text", 30] },
        { new GuideSessionStartedComposer(Asker, Helper), 3514, [10, "Asker", "hd-1", 1, "Helper", "hd-2"] },
        { new GuideSessionMessageComposer("hi", 10), 2964, ["hi", 10] },
        { new GuideSessionPartnerIsTypingComposer(true), 529, [true] },
        { new GuideSessionRequesterRoomComposer(7), 3580, [7] },
        { new GuideSessionInvitedToGuideRoomComposer(7, "Lobby"), 3875, [7, "Lobby"] },
        { new GuideSessionEndedComposer(HelpEnd.ByHelper), 3232, [2] },
        { new GuideSessionDetachedComposer(), 3194, [] },
        { new GuideSessionErrorComposer(HelpError.TooFewVotes), 2032, [3] },
        { new GuideTicketResolutionComposer(GuideTicketResolution.Invalid), 3205, [2] },
        { new ChatReviewSessionOfferedToGuideComposer(30), 904, [30] },
        { new ChatReviewSessionStartedComposer(120, "record"), 3100, [120, "record"] },
        { new ChatReviewSessionVotingStatusComposer([ReviewSeatStatus.Ok, ReviewSeatStatus.Searching]), 2082, [2, 1, 5] },
        { new ChatReviewSessionResultsComposer(ChatVote.None, ChatVote.VeryBad, [ReviewSeatStatus.Refused]), 3378, [-1, 2, 1, 4] },
        { new ChatReviewSessionDetachedComposer(), 1776, [] },
        { new GuideReportingStatusComposer(GuideReportingStatus.Free), 162, [0] },
        { new GuideReportingStatusComposer(GuideReportingStatus.Pending, new(HelpRequestType.Tour, 5, true, "A", "f", "no", "no")), 162, [1, 2, 5, true, "A", "f"] },
        { new GuideReportingStatusComposer(GuideReportingStatus.Pending, new(HelpRequestType.Help, 5, false, "A", "f", "text", "no")), 162, [1, 1, 5, false, "A", "f", "text"] },
        { new GuideReportingStatusComposer(GuideReportingStatus.Pending, new(HelpRequestType.BullyReport, 5, false, "A", "f", "no", "Lobby")), 162, [1, 3, 5, false, "A", "f", "Lobby"] },
        { new GuideReportingStatusComposer(GuideReportingStatus.Pending, new(HelpRequestType.BullyReport, 5, true, "A", "f", "no", "Lobby")), 162, [1, 3, 5, true] }
    };

    [Theory]
    [MemberData(nameof(Messages))]
    public void AMessageHasItsNumberAndFields(IServerPacket message, uint id, object[] fields)
    {
        var packet = new HabbiconTestSupport.RecordingPacket();
        message.Compose(packet);

        Assert.Equal(id, message.MessageId);
        Assert.Equal(fields, packet.Writes);
    }

    [Fact]
    public async Task EveryRequestReachesTheServiceWithItsFields()
    {
        var calls = new List<string>();
        T Recorder<T>() where T : class => CatalogSnapshotTestSupport.Proxy<T>((method, args) =>
        {
            calls.Add(string.Join(' ', args.Skip(1).Prepend(method)));

            return null;
        });
        var help = Recorder<IHelpService>();
        var reviews = Recorder<IChatReviewService>();
        (IPacketEvent Handler, object[] Fields)[] requests =
        [
            (new GuideSessionOnDutyUpdateEvent(Recorder<IHelperDutyService>()), [true, true, false, true]),
            (new GuideSessionCreateEvent(help), [1, "text"]),
            (new GuideSessionGuideDecidesEvent(help), [true]),
            (new GuideSessionRequesterCancelsEvent(help), []),
            (new GuideSessionMessageEvent(help), ["hi"]),
            (new GuideSessionIsTypingEvent(help), [true]),
            (new GuideSessionGetRequesterRoomEvent(help), []),
            (new GuideSessionInviteRequesterEvent(help), []),
            (new GuideSessionResolvedEvent(help), []),
            (new GuideSessionReportEvent(help), ["bad"]),
            (new GuideSessionFeedbackEvent(help), [false]),
            (new SubmitBullyReportEvent(reviews), [30, 7]),
            (new SubmitBullyReportEvent(reviews), [30]),
            (new ChatReviewGuideDecidesOnOfferEvent(reviews), [true]),
            (new ChatReviewGuideVoteEvent(reviews), [2]),
            (new ChatReviewGuideDetachedEvent(reviews), [])
        ];

        foreach (var (handler, fields) in requests) {
            await handler.Parse(null!, HabbiconTestSupport.Incoming(fields));
        }

        Assert.Equal(["Update True Tours, ChatReviews", "Ask 1 text", "Decide True", "Cancel", "Say hi", "SetTyping True", "ShowRequesterRoom", "InviteRequester",
            "Resolve", "Report bad", "CloseWithFeedback False", "Submit 30 7", "Submit 30 0", "Decide True", "Vote 2", "Leave"], calls);
    }

    [Fact]
    public void TheRequestsHaveTheirNumbers() => Assert.Equal(
        new uint[] { 2238, 3547, 3624, 165, 2110, 677, 1888, 1084, 3960, 3595, 1350, 3906, 1280, 3747, 2687 },
        new[]
        {
            ClientPacketHeader.GetTalentTrackLevelEvent, ClientPacketHeader.GuideSessionOnDutyUpdateEvent, ClientPacketHeader.GuideSessionCreateEvent,
            ClientPacketHeader.GuideSessionGuideDecidesEvent, ClientPacketHeader.GuideSessionRequesterCancelsEvent, ClientPacketHeader.GuideSessionMessageEvent,
            ClientPacketHeader.GuideSessionIsTypingEvent, ClientPacketHeader.GuideSessionGetRequesterRoomEvent, ClientPacketHeader.GuideSessionInviteRequesterEvent,
            ClientPacketHeader.GuideSessionResolvedEvent, ClientPacketHeader.GuideSessionReportEvent, ClientPacketHeader.GuideSessionFeedbackEvent,
            ClientPacketHeader.ChatReviewGuideDecidesOnOfferEvent, ClientPacketHeader.ChatReviewGuideVoteEvent, ClientPacketHeader.ChatReviewGuideDetachedEvent
        });

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task TheReportingStatusShowsARequestBeforeAReport(bool hasRequest, bool hasReport)
    {
        var request = new PendingHelpTicket(HelpRequestType.Help, 1, false);
        var report = new PendingHelpTicket(HelpRequestType.BullyReport, 2, false);
        var help = CatalogSnapshotTestSupport.Proxy<IHelpService>((_, _) => hasRequest ? request : null);
        var reviews = CatalogSnapshotTestSupport.Proxy<IChatReviewService>((_, _) => hasReport ? report : null);
        var (client, sent) = HabbiconTestSupport.Client(null);

        await new GetGuideReportingStatusEvent(help, reviews).Parse(client, HabbiconTestSupport.Incoming());

        var (expected, packets) = HabbiconTestSupport.Client(null);
        expected.Send(hasRequest ? new GuideReportingStatusComposer(GuideReportingStatus.Pending, request)
            : hasReport ? new GuideReportingStatusComposer(GuideReportingStatus.Pending, report)
            : new GuideReportingStatusComposer(GuideReportingStatus.Free));
        Assert.Equal(packets.Select(packet => Convert.ToHexString(packet.Payload)), sent.Select(packet => Convert.ToHexString(packet.Payload)));
    }
}
