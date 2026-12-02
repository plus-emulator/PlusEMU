using Examples.BattlePass;
using Microsoft.Extensions.DependencyInjection;
using Plus.Plugin;
using Plus.Plugin.Testing;
using Xunit;

namespace Plus.Tests.PluginTesting;

/// <summary>The battle pass example in the fake hotel: what the server part tells a player with and without the client part.</summary>
public sealed class BattlePassExampleTests
{
    private static readonly RoomInfo Lobby = new(new(1), "Lobby", new(99), "Owner");

    /// <summary>A hotel with a running season whose first tier needs 4 XP. A line of chat gives 2 XP.</summary>
    private static async Task<FakeHotel> WithSeasonAsync()
    {
        var hotel = await FakeHotel.StartAsync<BattlePassPlugin>();
        await hotel.Storage.Table<Season>().UpsertAsync(new Season { Id = 1, Name = "Winter", StartsAt = DateTime.UtcNow.AddDays(-1), EndsAt = DateTime.UtcNow.AddDays(30) });
        await hotel.Storage.Table<Tier>().UpsertAsync(new Tier { SeasonId = 1, Level = 1, XpNeeded = 4 });
        await hotel.Services.GetRequiredService<SeasonCatalog>().LoadAsync();

        return hotel;
    }

    [Fact]
    public async Task AReadyClientPartGetsTheProgressAfterEachGainAndNoBubbleFromTheServer()
    {
        await using var hotel = await WithSeasonAsync();
        var frank = await hotel.LoginAsync("Frank");
        await hotel.EnterRoomAsync(frank, Lobby);
        await hotel.ClientReadyAsync(frank);

        await hotel.SayAsync(frank, "one");
        var first = Assert.IsType<StateMessage>(frank.Messages[^1]);
        await hotel.SayAsync(frank, "two");
        var second = Assert.IsType<StateMessage>(frank.Messages[^1]);

        // The bar of the client part moves with every gain, and the client part shows the new tier itself.
        Assert.Equal((2L, 0), (first.Xp, first.Level));
        Assert.Equal((4L, 1), (second.Xp, second.Level));
        Assert.Empty(frank.Bubbles);
        Assert.Empty(hotel.Failures);
    }

    [Fact]
    public async Task APlayerWithoutTheClientPartGetsTheNewTierAsABubble()
    {
        await using var hotel = await WithSeasonAsync();
        var frank = await hotel.LoginAsync("Frank");
        await hotel.EnterRoomAsync(frank, Lobby);

        await hotel.SayAsync(frank, "one");
        await hotel.SayAsync(frank, "two");

        Assert.Equal("You reached tier 1 of the battle pass.", Assert.Single(frank.Bubbles).Text);
        Assert.Empty(frank.Messages);
        Assert.Empty(hotel.Failures);
    }
}
