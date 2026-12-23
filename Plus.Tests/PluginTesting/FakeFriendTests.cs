using Plus.Plugin;
using Plus.Plugin.Testing;
using Xunit;

namespace Plus.Tests.PluginTesting;

public sealed class FakeFriendTests
{
    [Fact]
    public async Task BefriendMakesTwoPlayersFriendsOfEachOther()
    {
        await using var hotel = await Fake.Start<DemoPlugin>();
        var frank = await hotel.InLobby("Frank");
        var ann = await hotel.InLobby("Ann");
        var bob = await hotel.InLobby("Bob");

        frank.Befriend(ann);

        Assert.True(await frank.IsFriendAsync(ann.Id));
        Assert.True(await ann.IsFriendAsync(frank.Id));
        Assert.False(await frank.IsFriendAsync(bob.Id));
        Assert.Equal([ann.Id], frank.Friends);
    }

    [Fact]
    public async Task AFriendCheckOfAPlayerWhoLoggedOutIsFalse()
    {
        await using var hotel = await Fake.Start<DemoPlugin>();
        var frank = await hotel.InLobby("Frank");
        var ann = await hotel.InLobby("Ann");
        frank.Befriend(ann);

        await hotel.LogoutAsync(frank);

        Assert.False(await frank.IsFriendAsync(ann.Id));
    }

    [Fact]
    public async Task ShownCategoriesLeaveOutPlayersWhoAreNoFriends()
    {
        await using var hotel = await Fake.Start<DemoPlugin>();
        var frank = await hotel.InLobby("Frank");
        var ann = await hotel.InLobby("Ann");
        var bob = await hotel.InLobby("Bob");
        frank.Befriend(ann);

        await frank.ShowFriendCategoriesAsync(new([new(1, "School")], new Dictionary<PlayerId, int> { [ann.Id] = 1, [bob.Id] = 1 }));

        Assert.Equal([new FriendCategory(1, "School")], frank.ShownFriendCategories.Categories);
        Assert.Equal(new Dictionary<PlayerId, int> { [ann.Id] = 1 }, frank.ShownFriendCategories.Friends);
    }

    [Fact]
    public async Task ShownCategoriesAreGoneAfterLogout()
    {
        await using var hotel = await Fake.Start<DemoPlugin>();
        var frank = await hotel.InLobby("Frank");
        var ann = await hotel.InLobby("Ann");
        frank.Befriend(ann);
        await frank.ShowFriendCategoriesAsync(new([new(1, "School")], new Dictionary<PlayerId, int> { [ann.Id] = 1 }));

        await hotel.LogoutAsync(frank);

        Assert.Empty(frank.ShownFriendCategories.Categories);
        Assert.Empty(frank.ShownFriendCategories.Friends);
    }

    [Fact]
    public async Task APlayerShowsNoCategoriesUntilAPluginShowsThem()
    {
        await using var hotel = await Fake.Start<DemoPlugin>();
        var frank = await hotel.InLobby("Frank");

        Assert.Empty(frank.ShownFriendCategories.Categories);
        Assert.Empty(frank.ShownFriendCategories.Friends);
    }

    [Theory]
    [InlineData(0, "Zero")]
    [InlineData(1, " ")]
    [InlineData(1, "Sch\nool")]
    [InlineData(1, "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    public async Task ACategoryThatBreaksARuleIsRefusedAsInTheEmulator(int id, string name)
    {
        await using var hotel = await Fake.Start<DemoPlugin>();
        var frank = await hotel.InLobby("Frank");

        var error = await Assert.ThrowsAsync<PluginCallException>(async () => await frank.ShowFriendCategoriesAsync(new([new(id, name)], new Dictionary<PlayerId, int>())));

        Assert.Equal(CallError.Invalid, error.Error);
        Assert.Empty(frank.ShownFriendCategories.Categories);
    }

    [Fact]
    public async Task TwoCategoriesWithOneIdOrAFriendInAMissingCategoryAreRefused()
    {
        await using var hotel = await Fake.Start<DemoPlugin>();
        var frank = await hotel.InLobby("Frank");
        var ann = await hotel.InLobby("Ann");
        frank.Befriend(ann);

        await Assert.ThrowsAsync<PluginCallException>(async () =>
            await frank.ShowFriendCategoriesAsync(new([new(1, "A"), new(1, "B")], new Dictionary<PlayerId, int>())));
        await Assert.ThrowsAsync<PluginCallException>(async () =>
            await frank.ShowFriendCategoriesAsync(new([new(1, "A")], new Dictionary<PlayerId, int> { [ann.Id] = 2 })));
        await Assert.ThrowsAsync<PluginCallException>(async () =>
            await frank.ShowFriendCategoriesAsync(new([.. Enumerable.Range(1, 101).Select(i => new FriendCategory(i, "C"))], new Dictionary<PlayerId, int>())));
    }

    [Fact]
    public async Task ShowingCategoriesToAPlayerWhoLoggedOutFails()
    {
        await using var hotel = await Fake.Start<DemoPlugin>();
        var frank = await hotel.InLobby("Frank");
        await hotel.LogoutAsync(frank);

        var error = await Assert.ThrowsAsync<PluginCallException>(async () => await frank.ShowFriendCategoriesAsync(FriendCategories.None));

        Assert.Equal(CallError.NotFound, error.Error);
    }
}
