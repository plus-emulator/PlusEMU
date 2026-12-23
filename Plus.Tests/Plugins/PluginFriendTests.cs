using Plus.Plugin.Protocol;
using Plus.Plugins;
using Xunit;

namespace Plus.Tests.Plugins;

/// <summary>The calls with which a plugin checks a friendship and shows friend categories. Frank (42) is online.</summary>
[Collection(nameof(PluginProcessTests))]
public sealed class PluginFriendTests
{
    [Fact]
    public async Task APluginLearnsWhetherAnotherPlayerIsAFriend()
    {
        await using var harness = await new PluginHarness().Add("roomer").Started();
        harness.Hotel.Online.Add(PluginHarness.Frank);
        harness.Hotel.Friendships[(42, 43)] = true;

        Assert.Equal("yes", harness.RunAndRead("roomer", "room", "friend", "43"));
        Assert.Equal("no", harness.RunAndRead("roomer", "room", "friend", "44"));
    }

    [Fact]
    public async Task AFriendCheckForAPlayerWhoIsNotOnlineIsFalse()
    {
        var launcher = new FakeLauncher();
        await using var harness = await new PluginHarness(launcher: launcher).Add("echo").Started();
        harness.Hotel.Friendships[(77, 43)] = true;

        var result = await launcher.Current.CallAsync(0, CallKind.PlayerIsFriend, WireCodec.Encode(new FriendQuery(77, 43)));

        Assert.Equal(CallStatus.Ok, result.Status);
        Assert.False(WireCodec.Decode<FriendAnswer>(result.Body).IsFriend);
    }

    [Fact]
    public async Task APluginShowsCategoriesInTheOrderItGaveThem()
    {
        await using var harness = await new PluginHarness().Add("roomer").Started();
        harness.Hotel.Online.Add(PluginHarness.Frank);

        Assert.Equal("ok", harness.RunAndRead("roomer", "room", "cats", "2=Work,1=School", "43=1,44=2,45=0"));

        var (player, categories, friends) = Assert.Single(harness.Hotel.ShownCategories);
        Assert.Equal(42, player);
        Assert.Equal([new FriendCategoryRow(2, "Work"), new FriendCategoryRow(1, "School")], categories);
        Assert.Equal([new FriendPlacement(43, 1), new FriendPlacement(44, 2), new FriendPlacement(45, 0)], friends.OrderBy(friend => friend.FriendId));
    }

    [Fact]
    public async Task APluginMayTakeAllCategoriesAway()
    {
        await using var harness = await new PluginHarness().Add("roomer").Started();
        harness.Hotel.Online.Add(PluginHarness.Frank);

        Assert.Equal("ok", harness.RunAndRead("roomer", "room", "cats", "-", "-"));

        var (_, categories, friends) = Assert.Single(harness.Hotel.ShownCategories);
        Assert.Empty(categories);
        Assert.Empty(friends);
    }

    [Theory]
    [InlineData("0=Zero", "-")]
    [InlineData("-1=Below", "-")]
    [InlineData("1=School,1=Work", "-")]
    [InlineData("1= ", "-")]
    [InlineData("1=Sch\u0007ool", "-")]
    [InlineData("1=School\u0085", "-")]
    [InlineData("1=School", "43=2")]
    [InlineData("1=School", "43=-1")]
    [InlineData("#101", "-")]
    [InlineData("1=AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA", "-")]
    public async Task CategoriesThatBreakARuleAreRefusedAndNothingIsShown(string categories, string friends)
    {
        await using var harness = await new PluginHarness().Add("roomer").Started();
        harness.Hotel.Online.Add(PluginHarness.Frank);

        Assert.StartsWith("error Invalid", harness.RunAndRead("roomer", "room", "cats", categories, friends));
        Assert.Empty(harness.Hotel.ShownCategories);
    }

    [Fact]
    public async Task OneHundredCategoriesWithNamesOfFiftyCharactersAreAllowed()
    {
        await using var harness = await new PluginHarness().Add("roomer").Started();
        harness.Hotel.Online.Add(PluginHarness.Frank);

        Assert.Equal("ok", harness.RunAndRead("roomer", "room", "cats", "#100", "-"));
        Assert.Equal("ok", harness.RunAndRead("roomer", "room", "cats", "1=" + new string('A', 50), "-"));
        Assert.Equal(2, harness.Hotel.ShownCategories.Count);
    }

    [Fact]
    public async Task ShowingCategoriesToAPlayerWhoIsNotOnlineFails()
    {
        var launcher = new FakeLauncher();
        await using var harness = await new PluginHarness(launcher: launcher).Add("echo").Started();

        var result = await launcher.Current.CallAsync(0, CallKind.PlayerFriendCategories,
            WireCodec.Encode(new FriendCategoryList(77, [new(1, "School")], [])));

        Assert.Equal(CallStatus.NotFound, result.Status);
        Assert.Equal(PluginState.Active, harness.Status("echo").State);
    }

    [Fact]
    public void TheFriendShapesReadBackWhatWasWritten()
    {
        var list = new FriendCategoryList(42, [new(1, "School"), new(2, "é")], [new(43, 1), new(44, 0)]);
        var read = WireCodec.Decode<FriendCategoryList>(WireCodec.Encode(list));

        Assert.Equal(new FriendQuery(42, 43), WireCodec.Decode<FriendQuery>(WireCodec.Encode(new FriendQuery(42, 43))));
        Assert.True(WireCodec.Decode<FriendAnswer>(WireCodec.Encode(new FriendAnswer(true))).IsFriend);
        Assert.Equal(42, read.PlayerId);
        Assert.Equal(list.Categories, read.Categories);
        Assert.Equal(list.Friends, read.Friends);
    }
}
