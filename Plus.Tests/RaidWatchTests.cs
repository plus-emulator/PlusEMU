using Plus.HabboHotel.Rooms;
using Xunit;

namespace Plus.Tests;

public sealed class RaidWatchTests
{
    private static readonly RaidRule Rule = new(4, TimeSpan.FromSeconds(20), TimeSpan.FromMinutes(2));
    private readonly RaidWatch _watch = new();
    private DateTimeOffset _now = new(2040, 1, 2, 3, 4, 5, TimeSpan.Zero);

    [Fact]
    public void AFewNewcomersAreNoRaid()
    {
        Assert.Equal(RaidFinding.None, Arrive(1, 2, 3));
        Assert.False(_watch.IsActive(_now, Rule));
        Assert.Null(_watch.LastRaidAt);
    }

    [Fact]
    public void EnoughNewcomersAtOnceAreARaid()
    {
        var finding = Arrive(1, 2, 3, 4);

        Assert.True(finding.HasStarted);
        Assert.Equal([1, 2, 3, 4], finding.Raiders.Order());
        Assert.True(_watch.IsActive(_now, Rule));
        Assert.Equal(_now, _watch.LastRaidAt);
        Assert.True(_watch.IsRaider(1));
    }

    [Fact]
    public void NewcomersSpreadOverTimeAreNoRaid()
    {
        foreach (var id in Enumerable.Range(1, 12)) {
            Assert.Equal(RaidFinding.None, Arrive(id));
            _now += TimeSpan.FromSeconds(7);
        }
    }

    [Fact]
    public void OnePlayerWhoKeepsComingBackCountsOnce() => Assert.Equal(RaidFinding.None, Arrive(1, 1, 1, 1, 1, 2, 3));

    [Fact]
    public void RegularVisitorsDoNotCount()
    {
        Assert.Equal(RaidFinding.None, Arrive([3, 4], 1, 2, 3, 4, 5));

        var finding = Arrive(6);
        Assert.Equal([1, 2, 5, 6], finding.Raiders.Order());
    }

    [Fact]
    public void EveryNewcomerIsLookedUpOnce()
    {
        Arrive([1, 2, 3, 4], 1, 2, 3, 4);

        Assert.Null(_watch.Arrive(5, _now, Rule));
        Assert.Null(_watch.Arrive(6, _now, Rule));
        Assert.Null(_watch.Arrive(7, _now, Rule));
        Assert.Equal([5, 6, 7, 8], _watch.Arrive(8, _now, Rule)!.Order());
    }

    [Fact]
    public void TheRaidGoesOnWhileNewcomersKeepComingFast()
    {
        Arrive(1, 2, 3, 4);
        _now += TimeSpan.FromSeconds(5);

        var finding = Arrive(5);
        Assert.False(finding.HasStarted);
        Assert.Equal([5], finding.Raiders);

        _now += TimeSpan.FromSeconds(30);
        Assert.Equal(RaidFinding.None, Arrive(6));
        Assert.True(_watch.IsActive(_now, Rule));
        Assert.False(_watch.IsRaider(6));
    }

    [Fact]
    public void ARaiderWhoReturnsDuringTheRaidIsFoundAgain()
    {
        Arrive(1, 2, 3, 4);
        _now += TimeSpan.FromSeconds(60);

        Assert.Equal([2], Arrive(2).Raiders);
    }

    [Fact]
    public void AfterTheCalmTheNextRaidIsANewOne()
    {
        Arrive(1, 2, 3, 4);
        _now += TimeSpan.FromMinutes(3);
        Assert.False(_watch.IsActive(_now, Rule));
        Assert.Equal(RaidFinding.None, Arrive(1));

        _now += TimeSpan.FromMinutes(1);
        var finding = Arrive(5, 6, 7, 8);
        Assert.True(finding.HasStarted);
        Assert.Equal(_now, _watch.LastRaidAt);
        Assert.Equal([5, 6, 7, 8], _watch.Raiders.Order());
    }

    [Theory]
    [InlineData(1, 1, 900, 900, 1, true)]
    [InlineData(0, 0, 604800, 10800, 2, true)]
    [InlineData(3, 1, 900, 900, 1, false)]
    [InlineData(-1, 1, 900, 900, 1, false)]
    [InlineData(1, 2, 900, 900, 1, false)]
    [InlineData(1, 1, 901, 900, 1, false)]
    [InlineData(1, 1, 900, 21600, 1, false)]
    [InlineData(1, 1, 900, 900, 3, false)]
    public void OnlyTheChoicesOfTheWindowAreValid(int sensitivity, int action, int banSeconds, int guardSeconds, int guardSensitivity, bool isValid) =>
        Assert.Equal(isValid, new RaidProtectionSettings(true, (RaidSensitivity)sensitivity, (RaidAction)action, banSeconds, true, guardSeconds,
            (RaidSensitivity)guardSensitivity).IsValid);

    private RaidFinding Arrive(params int[] users) => Arrive([], users);

    private RaidFinding Arrive(int[] regulars, params int[] users)
    {
        var finding = RaidFinding.None;

        foreach (var user in users) {
            if (_watch.Arrive(user, _now, Rule) is { } unknown) {
                var found = _watch.Find(unknown, regulars, _now, Rule);
                finding = found == RaidFinding.None ? finding : new(found.HasStarted || finding.HasStarted, [.. finding.Raiders, .. found.Raiders]);
            }
        }

        return finding;
    }
}
