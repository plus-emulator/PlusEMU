using Plus.Plugin;
using Xunit;

namespace Plus.Tests;

public sealed class CampaignWindowTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset End = new(2026, 12, 31, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void TheStartIsInclusiveAndTheEndIsExclusive()
    {
        var window = new CampaignWindow(true, Start, End);

        Assert.Equal(CampaignStatus.Upcoming, window.StatusAt(Start.AddTicks(-1)));
        Assert.Equal(CampaignStatus.Live, window.StatusAt(Start));
        Assert.Equal(CampaignStatus.Live, window.StatusAt(Start.AddTicks(1)));
        Assert.Equal(CampaignStatus.Live, window.StatusAt(End.AddTicks(-1)));
        Assert.Equal(CampaignStatus.Ended, window.StatusAt(End));
        Assert.Equal(CampaignStatus.Ended, window.StatusAt(End.AddYears(1)));
    }

    [Fact]
    public void ADisabledCampaignIsOffAtEveryTime()
    {
        var window = new CampaignWindow(false, Start, End);

        Assert.All(new[] { Start.AddDays(-1), Start, Start.AddDays(1), End, End.AddDays(1) },
            at => Assert.Equal(CampaignStatus.Off, window.StatusAt(at)));
        Assert.Equal(CampaignStatus.Off, new CampaignWindow(false, null, null).StatusAt(Start));
    }

    [Fact]
    public void ANullBoundIsOpen()
    {
        Assert.Equal(CampaignStatus.Live, new CampaignWindow(true, null, null).StatusAt(DateTimeOffset.MinValue));
        Assert.Equal(CampaignStatus.Live, new CampaignWindow(true, null, End).StatusAt(Start.AddYears(-10)));
        Assert.Equal(CampaignStatus.Ended, new CampaignWindow(true, null, End).StatusAt(End));
        Assert.Equal(CampaignStatus.Upcoming, new CampaignWindow(true, Start, null).StatusAt(Start.AddTicks(-1)));
        Assert.Equal(CampaignStatus.Live, new CampaignWindow(true, Start, null).StatusAt(End.AddYears(10)));
    }

    [Fact]
    public void TheNextBoundaryIsTheFirstStartOrEndAfterNow()
    {
        var window = new CampaignWindow(true, Start, End);

        Assert.Equal(Start, window.NextBoundaryAfter(Start.AddDays(-3)));
        Assert.Equal(Start, window.NextBoundaryAfter(Start.AddTicks(-1)));
        Assert.Equal(End, window.NextBoundaryAfter(Start));
        Assert.Equal(End, window.NextBoundaryAfter(End.AddTicks(-1)));
        Assert.Null(window.NextBoundaryAfter(End));
        Assert.Null(window.NextBoundaryAfter(End.AddDays(1)));
    }

    [Fact]
    public void TimeAloneNeverChangesAnOpenOrDisabledWindow()
    {
        Assert.Null(new CampaignWindow(true, null, null).NextBoundaryAfter(Start));
        Assert.Null(new CampaignWindow(true, Start, null).NextBoundaryAfter(Start));
        Assert.Equal(End, new CampaignWindow(true, null, End).NextBoundaryAfter(Start));
        Assert.Null(new CampaignWindow(false, Start, End).NextBoundaryAfter(Start.AddDays(-1)));
    }

    [Fact]
    public void AWindowIsValidOnlyWhenItEndsAfterItStarts()
    {
        Assert.True(new CampaignWindow(true, Start, End).IsValid);
        Assert.True(new CampaignWindow(true, null, End).IsValid);
        Assert.True(new CampaignWindow(true, Start, null).IsValid);
        Assert.True(new CampaignWindow(false, null, null).IsValid);
        Assert.False(new CampaignWindow(true, Start, Start).IsValid);
        Assert.False(new CampaignWindow(false, End, Start).IsValid);
    }
}
