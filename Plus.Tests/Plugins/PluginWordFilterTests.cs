using Plus.Plugins;
using Xunit;

namespace Plus.Tests.Plugins;

/// <summary>The word filter, used by a plugin in a real plugin process.</summary>
[Collection(nameof(PluginProcessTests))]
public sealed class PluginWordFilterTests
{
    private static Task<PluginHarness> Roomer()
    {
        var harness = new PluginHarness().Add("roomer");
        harness.Hotel.Online.Add(PluginHarness.Frank);

        return harness.Started();
    }

    private static string Filter(PluginHarness harness, params string[] words) => harness.RunAndRead("roomer", "filter", words);

    [Fact]
    public async Task APluginGetsTheAnswerOfTheHotelForItsTextAndRoom()
    {
        await using var harness = await Roomer();

        Assert.Equal("a *** day|False", Filter(harness, "check", "-", "a", "bad", "day"));
        Assert.Equal("*** spam|True", Filter(harness, "check", "15", "bad", "spam"));
        Assert.Equal("|False", Filter(harness, "check", "-"));

        Assert.Equal([("a bad day", 0), ("bad spam", 15), ("", 0)], harness.Hotel.FilterAsks);
    }

    [Fact]
    public async Task ATextOfMoreThan4096CharactersIsRefused()
    {
        await using var harness = await Roomer();

        Assert.Equal("4096|False", Filter(harness, "long", "4096"));
        Assert.Equal("error Invalid", Filter(harness, "long", "4097"));

        Assert.Equal(4096, Assert.Single(harness.Hotel.FilterAsks).Text.Length);
    }

    [Fact]
    public async Task AFilteredTextOfMoreThan1MbIsRefusedAndThePluginProcessStaysAlive()
    {
        await using var harness = await Roomer();
        var process = harness.Status("roomer").ProcessId;
        harness.Hotel.BadWordReplacement = new string('x', 900_000);
        Assert.Equal("900000|False", Filter(harness, "size", "bad"));

        harness.Hotel.BadWordReplacement = new string('x', 1_100_000);
        Assert.Equal("error Invalid", Filter(harness, "size", "bad"));

        Assert.Equal("fine|False", Filter(harness, "check", "-", "fine"));
        var status = harness.Status("roomer");
        Assert.Equal((PluginState.Active, process, 0), (status.State, status.ProcessId, status.Restarts));
    }
}
