using Microsoft.Extensions.Time.Testing;
using Plus.HabboHotel.Campaigns;
using Xunit;

namespace Plus.Tests;

public sealed class HotelTimeTests
{
    // Winter is UTC+1 and summer is UTC+2. In 2027 the clock jumps from 02:00 to 03:00 on 28 March and goes back from 03:00 to 02:00 on 31 October.
    private static readonly HotelTime Time = new(Clock());

    [Theory]
    [InlineData("2027-01-15 12:00", "2027-01-15T11:00:00Z")]
    [InlineData("2027-07-01T12:00", "2027-07-01T10:00:00Z")]
    [InlineData("2027-03-28 01:59", "2027-03-28T00:59:00Z")]
    [InlineData("2027-03-28 03:00", "2027-03-28T01:00:00Z")]
    public void AHotelTimeBecomesUtc(string text, string utc)
    {
        Assert.True(Time.TryToUtc(text, out var result));
        Assert.Equal(DateTimeOffset.Parse(utc), result);
        Assert.Equal(TimeSpan.Zero, result!.Value.Offset);
    }

    [Theory]
    [InlineData("2027-03-28 02:00")]
    [InlineData("2027-03-28 02:30")]
    [InlineData("2027-03-28 02:59")]
    public void ATimeTheClockSkipsIsRefused(string text) => Assert.False(Time.TryToUtc(text, out _));

    [Fact]
    public void ARepeatedTimeTakesTheFirstOne()
    {
        Assert.True(Time.TryToUtc("2027-10-31 02:30", out var repeated));
        Assert.Equal(new DateTimeOffset(2027, 10, 31, 0, 30, 0, TimeSpan.Zero), repeated);

        Assert.True(Time.TryToUtc("2027-10-31 03:00", out var after));
        Assert.Equal(new DateTimeOffset(2027, 10, 31, 2, 0, 0, TimeSpan.Zero), after);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void EmptyTextIsAnOpenBound(string text)
    {
        Assert.True(Time.TryToUtc(text, out var result));
        Assert.Null(result);
    }

    [Theory]
    [InlineData("tomorrow")]
    [InlineData("2027-13-01 12:00")]
    [InlineData("31-12-2027 12:00")]
    public void UnreadableTextIsRefused(string text) => Assert.False(Time.TryToUtc(text, out _));

    private static FakeTimeProvider Clock()
    {
        var summer = TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 5, DayOfWeek.Sunday);
        var winter = TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 3, 0, 0), 10, 5, DayOfWeek.Sunday);
        var rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(DateTime.MinValue.Date, DateTime.MaxValue.Date, TimeSpan.FromHours(1), summer, winter);
        var clock = new FakeTimeProvider(new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero));
        clock.SetLocalTimeZone(TimeZoneInfo.CreateCustomTimeZone("hotel", TimeSpan.FromHours(1), "hotel", "hotel", "hotel summer", [rule]));

        return clock;
    }
}
