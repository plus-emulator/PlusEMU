using Plus.Plugin;
using Plus.Plugin.Testing;
using Xunit;

namespace MyPlugin.Tests;

public sealed class MyPluginTests
{
    private static readonly RoomInfo Lobby = new(new(1), "Lobby", new(1), "Owner");

    [Fact]
    public async Task APlayerWhoLogsInIsWelcomed()
    {
        await using var hotel = await FakeHotel.StartAsync<MyPluginPlugin>();

        var frank = await hotel.LoginAsync("Frank");

        Assert.Equal("Welcome to the hotel, Frank!", Assert.Single(frank.Bubbles).Text);
    }

    [Fact]
    public async Task TheOwnerCanSwitchTheWelcomeOff()
    {
        await using var hotel = await FakeHotel.StartAsync<MyPluginPlugin>(options => options.Settings["welcome_on_login"] = "false");

        var frank = await hotel.LoginAsync("Frank");

        Assert.Empty(frank.Bubbles);
    }

    [Fact]
    public async Task TheHelloCommandAnswers()
    {
        await using var hotel = await FakeHotel.StartAsync<MyPluginPlugin>();
        var frank = await hotel.LoginAsync("Frank");
        await hotel.EnterRoomAsync(frank, Lobby);

        await hotel.SayAsync(frank, ":hello");

        Assert.Equal("Hello, Frank!", frank.Whispers[^1]);
    }
}
