using Microsoft.Extensions.DependencyInjection;
using Plus.Plugin;
using Plus.Plugin.Testing;
using Xunit;

namespace Plus.Tests.PluginTesting;

[Command("check")]
public sealed class CheckWordsCommand(IWordFilter filter) : ICommand
{
    public async ValueTask ExecuteAsync(CommandContext context)
    {
        var result = await filter.CheckAsync(string.Join(' ', context.Arguments));
        context.Reply($"{result.Text}|{result.HasBannedWord}");
    }
}

public sealed class FakeWordFilterTests
{
    private static async Task<(FakeHotel Hotel, IWordFilter Filter)> Start()
    {
        var hotel = await Fake.Start<DemoPlugin>();

        return (hotel, hotel.Services.GetRequiredService<IWordFilter>());
    }

    [Fact]
    public async Task APluginReadsTheTextWithTheWordsThatTheTestAddedReplaced()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(CheckWordsCommand));
        var frank = await hotel.InLobby("Frank");
        hotel.AddFilteredWord("bad", "***");

        await hotel.SayAsync(frank, ":check a BAD day");

        Assert.Equal(["a *** day|False"], frank.Whispers);
    }

    [Fact]
    public async Task ATextWithABannedWordIsMarkedByTheRuleOfTheHotel()
    {
        var (hotel, filter) = await Start();
        await using var _ = hotel;
        hotel.AddBannedWord("spam");

        Assert.True((await filter.CheckAsync("buy SPAM")).HasBannedWord);
        Assert.True((await filter.CheckAsync("buy s.p_a m")).HasBannedWord);
        Assert.False((await filter.CheckAsync("buy ham")).HasBannedWord);
    }

    [Fact]
    public async Task ACleanTextAndAnEmptyTextComeBackUnchanged()
    {
        var (hotel, filter) = await Start();
        await using var _ = hotel;
        hotel.AddFilteredWord("bad", "***");
        hotel.AddBannedWord("spam");

        Assert.Equal(new FilteredText("Hello there.", false), await filter.CheckAsync("Hello there."));
        Assert.Equal(new FilteredText("", false), await filter.CheckAsync(""));
    }

    [Fact]
    public async Task TheWordsOfARoomAreReplacedOnlyThereAndOnlyWhileItIsLoaded()
    {
        var (hotel, filter) = await Start();
        await using var _ = hotel;
        var room = hotel.Rooms.AddRoom(Fake.Lobby);
        room.FilteredWords.Add("pizza");

        Assert.Equal("Bobba time", (await filter.CheckAsync("Pizza time", room.Info.Id)).Text);
        Assert.Equal("Pizza time", (await filter.CheckAsync("Pizza time")).Text);
        Assert.Equal("Pizza time", (await filter.CheckAsync("Pizza time", new RoomId(99))).Text);

        room.Loaded = false;

        Assert.Equal("Pizza time", (await filter.CheckAsync("Pizza time", room.Info.Id)).Text);
    }

    [Fact]
    public async Task ATextOfMoreThan4096CharactersIsRefused()
    {
        var (hotel, filter) = await Start();
        await using var _ = hotel;

        Assert.Equal(4096, (await filter.CheckAsync(new string('é', 4096))).Text.Length);
        var refused = await Assert.ThrowsAsync<PluginCallException>(async () => await filter.CheckAsync(new string('é', 4097)));
        Assert.Equal(CallError.Invalid, refused.Error);
    }

    [Fact]
    public async Task ABannedWordIsAlsoReplacedInTheText()
    {
        var (hotel, filter) = await Start();
        await using var _ = hotel;
        hotel.AddBannedWord("spam");

        var result = await filter.CheckAsync("SPAM here");

        Assert.True(result.HasBannedWord);
        Assert.DoesNotContain("spam", result.Text, StringComparison.OrdinalIgnoreCase);
        Assert.EndsWith(" here", result.Text);
        Assert.NotEqual(" here", result.Text);
    }

    [Fact]
    public async Task ABannedWordCanHaveItsOwnReplacement()
    {
        var (hotel, filter) = await Start();
        await using var _ = hotel;
        hotel.AddBannedWord("spam", "***");

        Assert.Equal(new FilteredText("*** here", true), await filter.CheckAsync("SPAM here"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("abcdefghijklmnop")]
    public async Task ARoomFilterWordThatIsEmptyOrLongerThan15CharactersIsRefused(string word)
    {
        await using var hotel = await Fake.Start<DemoPlugin>();
        var room = hotel.Rooms.AddRoom(Fake.Lobby);
        room.FilteredWords.Add("abcdefghijklmno");

        Assert.ThrowsAny<ArgumentException>(() => room.FilteredWords.Add(word));

        Assert.Equal("abcdefghijklmno", Assert.Single(room.FilteredWords));
    }

    [Fact]
    public async Task TheSpacesAtTheEndOfATextStay()
    {
        var (hotel, filter) = await Start();
        await using var _ = hotel;
        hotel.AddFilteredWord("bad", "***");
        var room = hotel.Rooms.AddRoom(Fake.Lobby);
        room.FilteredWords.Add("pizza");

        Assert.Equal("***   ", (await filter.CheckAsync("bad   ")).Text);
        Assert.Equal("*** Bobba  ", (await filter.CheckAsync("bad pizza  ", room.Info.Id)).Text);
    }
}
