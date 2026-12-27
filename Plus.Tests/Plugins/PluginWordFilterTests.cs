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
}
