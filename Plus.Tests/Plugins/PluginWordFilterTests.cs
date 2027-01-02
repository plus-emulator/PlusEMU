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

    private static string Hide(PluginHarness harness, params string[] words) => harness.RunAndRead("roomer", "hide", words);

    private static string Apple(string text) => text.Replace("apple", "Bobba");

    [Fact]
    public async Task OneCallGivesTheTextOfEveryReaderWhoHidesAWordOfIt()
    {
        await using var harness = await Roomer();
        harness.Hotel.Hides[7] = Apple;
        harness.Hotel.Hides[8] = text => text.Replace("pear", "Bobba");

        Assert.Equal("7=I like Bobba pie", Hide(harness, "7,8,9", "I", "like", "apple", "pie"));

        var asked = Assert.Single(harness.Hotel.HideAsks);
        Assert.Equal("I like apple pie", asked.Text);
        Assert.Equal([7, 8, 9], asked.Readers.Order());
    }

    [Fact]
    public async Task ATextThatNobodyHidesAWordOfGivesAnEmptyAnswer()
    {
        await using var harness = await Roomer();
        harness.Hotel.Hides[7] = Apple;

        Assert.Equal("none", Hide(harness, "7,8", "a", "pear"));
    }

    [Fact]
    public async Task AReaderWhoIsGivenTwiceIsInTheAnswerOnce()
    {
        await using var harness = await Roomer();
        harness.Hotel.Hides[7] = Apple;

        Assert.Equal("7=Bobba", Hide(harness, "7,7", "apple"));
    }

    [Fact]
    public async Task NoReadersNeedNoAskOfTheHotel()
    {
        await using var harness = await Roomer();

        Assert.Equal("none", Hide(harness, "-", "apple"));

        Assert.Empty(harness.Hotel.HideAsks);
    }

    [Fact]
    public async Task ATextOfMoreThan4096CharactersIsNotHidden()
    {
        await using var harness = await Roomer();

        Assert.Equal("0", Hide(harness, "long", "4096"));
        Assert.Equal("error Invalid", Hide(harness, "long", "4097"));

        Assert.Equal(4096, Assert.Single(harness.Hotel.HideAsks).Text.Length);
    }

    [Fact]
    public async Task MoreThan500ReadersAreRefused()
    {
        await using var harness = await Roomer();

        Assert.Equal("0|0", Hide(harness, "many", "500"));
        Assert.Equal("error Invalid", Hide(harness, "many", "501"));

        Assert.Equal(500, Assert.Single(harness.Hotel.HideAsks).Readers.Length);
    }

    [Fact]
    public async Task AnAnswerThatIsTooLargeForAMessageIsRefusedAndThePluginProcessStaysAlive()
    {
        await using var harness = await Roomer();
        var process = harness.Status("roomer").ProcessId;

        for (var id = 1; id <= 500; id++) {
            harness.Hotel.Hides[id] = _ => new string('x', 1_000);
        }

        Assert.Equal("500|1000", Hide(harness, "many", "500"));

        // 500 texts of 20,000 characters are 10 MB.
        for (var id = 1; id <= 500; id++) {
            harness.Hotel.Hides[id] = _ => new string('x', 20_000);
        }

        Assert.Equal("error Invalid", Hide(harness, "many", "500"));

        harness.Hotel.Hides.Clear();
        Assert.Equal("none", Hide(harness, "7", "fine"));
        var status = harness.Status("roomer");
        Assert.Equal((PluginState.Active, process, 0), (status.State, status.ProcessId, status.Restarts));
    }
}
