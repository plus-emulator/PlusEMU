using Plus.HabboHotel.Helpers;
using Xunit;

namespace Plus.Tests;

public sealed class ChatReviewTests
{
    private static readonly DateTimeOffset At = new(2042, 1, 2, 3, 4, 5, TimeSpan.Zero);

    [Theory]
    [InlineData(ChatVote.Ok, ChatVote.Ok, ChatVote.Ok, ChatVote.Bad)]
    [InlineData(ChatVote.Bad, ChatVote.Bad, ChatVote.Bad, ChatVote.VeryBad)]
    [InlineData(ChatVote.Bad, ChatVote.Bad, ChatVote.VeryBad, ChatVote.Ok)]
    [InlineData(ChatVote.VeryBad, ChatVote.VeryBad, ChatVote.VeryBad, ChatVote.Bad)]
    [InlineData(ChatVote.None, ChatVote.Ok, ChatVote.Ok, ChatVote.Bad, ChatVote.VeryBad)]
    [InlineData(ChatVote.None, ChatVote.Ok, ChatVote.Ok)]
    [InlineData(ChatVote.None)]
    public void MoreThanHalfOfTheVotesDecide(ChatVote verdict, params ChatVote[] votes) => Assert.Equal(verdict, ChatReviewVerdict.Of(votes, 3));

    [Theory]
    [InlineData(ChatVote.Ok, ChatVote.Ok, true)]
    [InlineData(ChatVote.Bad, ChatVote.VeryBad, true)]
    [InlineData(ChatVote.VeryBad, ChatVote.Bad, true)]
    [InlineData(ChatVote.Ok, ChatVote.Bad, false)]
    [InlineData(ChatVote.Bad, ChatVote.Ok, false)]
    [InlineData(ChatVote.None, ChatVote.Ok, false)]
    [InlineData(ChatVote.Ok, ChatVote.None, false)]
    public void AVoteAgreesWhenItIsOnTheSameSide(ChatVote vote, ChatVote verdict, bool agrees) => Assert.Equal(agrees, ChatReviewVerdict.Agrees(vote, verdict));

    [Fact]
    public void EveryVoteHasAStatus() =>
        Assert.Equal([ReviewSeatStatus.Waiting, ReviewSeatStatus.Ok, ReviewSeatStatus.Bad, ReviewSeatStatus.VeryBad],
            new[] { ChatVote.None, ChatVote.Ok, ChatVote.Bad, ChatVote.VeryBad }.Select(ChatReviewVerdict.StatusOf));

    [Fact]
    public void TheRecordNumbersThePlayersAndHidesTheirNames()
    {
        ChatReviewLine[] lines =
        [
            new(20, "hi BULLY", At),
            new(30, "you are dumb; really, Victim.X!", At.AddSeconds(1)),
            new(20, "stop\rit <b>now</b>", At.AddSeconds(2)),
            new(40, "be nice, bullying is bad", At.AddSeconds(3))
        ];

        Assert.Equal("2042-01-02-03-04-05;1;hi ***\r" +
                     "2042-01-02-03-04-06;0;you are dumb, really, ***!\r" +
                     "2042-01-02-03-04-07;1;stop it ‹b›now‹/b›\r" +
                     "2042-01-02-03-04-08;2;be nice, bullying is bad",
            ChatReviewRecord.Write(lines, 30, ["Bully", "Victim.X", "Victim"]));
    }

    [Fact]
    public void ThereIsNoRecordWhenTheSuspectSaidNothing() => Assert.Null(ChatReviewRecord.Write([new(20, "hi", At)], 30, []));
}
