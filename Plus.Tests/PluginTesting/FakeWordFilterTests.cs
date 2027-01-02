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

    private static Dictionary<PlayerId, string> Of(IReadOnlyDictionary<PlayerId, string> hidden) => new(hidden);

    [Fact]
    public async Task ATextIsGivenAsEachPlayerWhoHidesAWordOfItSeesIt()
    {
        var (hotel, filter) = await Start();
        await using var _ = hotel;
        var bob = await hotel.InLobby("Bob");
        var carla = await hotel.InLobby("Carla");
        var dora = await hotel.InLobby("Dora");
        var eve = await hotel.InLobby("Eve");
        bob.HideWords("apple");
        carla.HideWords("pear");
        eve.HideWords("pie", "like");

        var hidden = await filter.HideForAsync("I like APPLE pie", [bob.Id, carla.Id, dora.Id, eve.Id, new PlayerId(999)]);

        Assert.Equal(new() { [bob.Id] = "I like Bobba pie", [eve.Id] = "I Bobba APPLE Bobba" }, Of(hidden));
    }

    [Fact]
    public async Task AReaderWhoIsNotOnlineIsNotInTheAnswer()
    {
        var (hotel, filter) = await Start();
        await using var _ = hotel;
        var bob = await hotel.InLobby("Bob");
        bob.HideWords("apple");
        await hotel.LogoutAsync(bob);

        Assert.Empty(await filter.HideForAsync("apple", [bob.Id]));
    }

    [Fact]
    public async Task TheLastWordsOfAPlayerCount()
    {
        var (hotel, filter) = await Start();
        await using var _ = hotel;
        var bob = await hotel.InLobby("Bob");

        bob.HideWords("apple");
        bob.HideWords("pear");
        Assert.Equal(new() { [bob.Id] = "apple Bobba" }, Of(await filter.HideForAsync("apple pear", [bob.Id])));

        bob.HideWords();
        Assert.Empty(await filter.HideForAsync("apple pear", [bob.Id]));
    }

    // The rules of the real filter: inside longer words, the longest word first, and a replacement is never replaced again.
    [Theory]
    [InlineData("pineapples", "pineBobbas", "apple")]
    [InlineData("an Apple a day  ", "an Bobba a day  ", "app", "apple")]
    [InlineData("pie", "Bobba", "pie", "bob")]
    [InlineData("ÄPFEL und Birnen", "Bobba und Birnen", "äpfel")]
    public async Task AWordIsHiddenAsTheHotelHidesIt(string text, string shown, params string[] words)
    {
        var (hotel, filter) = await Start();
        await using var _ = hotel;
        var bob = await hotel.InLobby("Bob");
        bob.HideWords(words);

        Assert.Equal(new() { [bob.Id] = shown }, Of(await filter.HideForAsync(text, [bob.Id])));
    }

    [Fact]
    public async Task TheWordsOfAPlayerAreNotThoseOfTheHotelOrTheRoom()
    {
        var (hotel, filter) = await Start();
        await using var _ = hotel;
        hotel.AddFilteredWord("bad", "***");
        var bob = await hotel.InLobby("Bob");
        bob.HideWords("apple");

        Assert.Equal(new() { [bob.Id] = "bad Bobba" }, Of(await filter.HideForAsync("bad apple", [bob.Id])));
        Assert.Equal("*** apple", (await filter.CheckAsync("bad apple")).Text);
    }

    [Fact]
    public async Task ATooLongTextAndTooManyReadersAreRefused()
    {
        var (hotel, filter) = await Start();
        await using var _ = hotel;
        var bob = await hotel.InLobby("Bob");
        bob.HideWords("ééé");
        var readers = Enumerable.Range(1_000, 499).Select(id => new PlayerId(id)).Append(bob.Id).ToList();

        Assert.Equal(bob.Id, Assert.Single(await filter.HideForAsync(new string('é', 4096), readers)).Key);
        var text = await Assert.ThrowsAsync<PluginCallException>(async () => await filter.HideForAsync(new string('é', 4097), [bob.Id]));
        var many = await Assert.ThrowsAsync<PluginCallException>(async () => await filter.HideForAsync("hello", [.. readers, new PlayerId(5_000)]));

        Assert.Equal((CallError.Invalid, CallError.Invalid), (text.Error, many.Error));
        Assert.Empty(await filter.HideForAsync("hello", []));
    }
}
