using Microsoft.Extensions.Time.Testing;
using Plus.Plugins;
using Xunit;

namespace Plus.Tests.Plugins;

/// <summary>Each reason of a status has a fixed word, so a program does not have to read the text.</summary>
public sealed class PluginReasonCodeTests
{
    [Fact]
    public void ThePageAboutRconCommandsListsEveryCode() =>
        Assert.Equal(Enum.GetValues<ReasonCode>().Where(code => code != ReasonCode.None).Select(PluginReason.Word).Order(StringComparer.Ordinal), MarketplaceHotel.DocumentedCodes.Order(StringComparer.Ordinal));

    [Theory]
    [InlineData(ReasonCode.None, "")]
    [InlineData(ReasonCode.NotAStop, "not_a_stop")]
    [InlineData(ReasonCode.CallsStillRunAfterStop, "calls_still_run_after_stop")]
    public void ACodeIsAWordInLowerCaseWithUnderscores(ReasonCode code, string word) => Assert.Equal(word, PluginReason.Word(code));

    [Fact]
    public async Task ANormalStatusHasNoCode()
    {
        await using var hotel = await new MarketplaceHotel().Install("echo").Started();

        Assert.Equal("", (await hotel.Ask("status", "echo")).Text("reasonCode"));
        Assert.Equal("", (await hotel.Do("echo", "77aa", "start", "echo", "77aa")).Text("reasonCode"));
    }

    [Fact]
    public async Task AStartSaysWhenThePluginRunsWithOtherFiles()
    {
        await using var hotel = await new MarketplaceHotel().Install("echo").Started();
        hotel.PutFiles("echo", content: "two");
        hotel.List("echo");

        var status = await hotel.Do("echo", "77aa", "start", "echo", "77aa");

        Assert.Equal(("failed", "The plugin runs with other files than the start list names. Stop it first.", "runs_other_files"), (status.Text("result"), status.Text("reason"), status.Text("reasonCode")));
    }

    [Fact]
    public async Task AStopThatALaterStopTookOverSaysSo()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        await using var hotel = await new MarketplaceHotel(clock: clock).Install("echo").Started();
        await hotel.Do("echo", "5d0e", "stop", "echo", "5d0e");
        await hotel.Do("echo", "66bb", "stop", "echo", "66bb");

        clock.Advance(TimeSpan.FromMinutes(5));
        await PluginHarness.Until(() => hotel.Ask("stop", "echo", "5d0e").Result.Text("result") == "ended", "the first stop has ended");

        Assert.Equal("ended_taken_over", (await hotel.Ask("stop", "echo", "5d0e")).Text("reasonCode"));
    }

    [Fact]
    public async Task TheStateOfAPluginThatTheOwnerSwitchedOffHasACode()
    {
        await using var hotel = await new MarketplaceHotel().Install("echo").Started();
        await hotel.Do("echo", "77aa", "start", "echo", "77aa");

        await hotel.Run("disable", "echo");

        Assert.Equal("ended_not_running", (await hotel.Ask("status", "echo")).Text("reasonCode"));

        await using var other = new MarketplaceHotel().Install("keeper");
        await other.Started();
        await other.Run("disable", "keeper");
        Assert.Equal("switched_off_by_owner", (await other.Ask("status", "keeper")).Text("reasonCode"));
    }
}
