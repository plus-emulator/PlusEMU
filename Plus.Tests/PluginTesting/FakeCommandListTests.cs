using Plus.Plugin;
using Plus.Plugin.Testing;
using Xunit;

namespace Plus.Tests.PluginTesting;

[Command("cmds", Description = "Lists the commands")]
public sealed class ListCommandsCommand : ICommand
{
    public async ValueTask ExecuteAsync(CommandContext context) =>
        context.Reply(string.Join(",", (await context.Player.CommandsAsync()).Select(command => command.Name)));
}

public sealed class FakeCommandListTests
{
    [Fact]
    public async Task APlayerGetsTheCommandsOfTheHotelAndOfThePluginSortedByName()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(PingCommand), typeof(GiftCommand));
        hotel.AddHotelCommand("ha", "%message%", "Send a message to the entire hotel.");
        hotel.AddHotelCommand("about");
        var frank = await hotel.InLobby("Frank");

        Assert.Equal(
        [
            new CommandInfo("about", "", ""),
            new CommandInfo("ha", "%message%", "Send a message to the entire hotel."),
            new CommandInfo("ping", "", "Answers pong"),
        ], await frank.CommandsAsync());
    }

    [Fact]
    public async Task OnlyTheCommandsThatThePlayerMayUseAreListed()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(PingCommand), typeof(GiftCommand));
        hotel.AddHotelCommand("hal", "%link% %message%", "Send a message with a link.", "command.hal");
        hotel.AddHotelCommand("about");
        var frank = (await hotel.InLobby("Frank")).Grant("demo.gift");
        var ann = await hotel.InLobby("Ann");

        Assert.Equal(["about", "gift", "ping"], (await frank.CommandsAsync()).Select(command => command.Name));
        Assert.Equal(new CommandInfo("gift", "<name> <amount> [note]", "Gives duckets"), (await frank.CommandsAsync()).Single(command => command.Name == "gift"));
        Assert.Equal(["about", "ping"], (await ann.CommandsAsync()).Select(command => command.Name));

        ann.Grant("command.hal");

        Assert.Equal(new CommandInfo("hal", "%link% %message%", "Send a message with a link."), (await ann.CommandsAsync()).Single(command => command.Name == "hal"));
    }

    [Fact]
    public async Task TheCommandsAreSortedByNameInOrdinalOrder()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(PingCommand));
        hotel.AddHotelCommand("ab");
        hotel.AddHotelCommand("a_b");
        hotel.AddHotelCommand("a1");
        hotel.AddHotelCommand("a");
        var frank = await hotel.InLobby("Frank");

        Assert.Equal(["a", "a1", "a_b", "ab", "ping"], (await frank.CommandsAsync()).Select(command => command.Name));
    }

    [Fact]
    public async Task APlayerWhoIsOfflineGetsAnEmptyList()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(PingCommand));
        hotel.AddHotelCommand("about");
        var ann = hotel.AddPlayer("Ann");
        var frank = await hotel.InLobby("Frank");

        Assert.Empty(await ann.CommandsAsync());

        await hotel.LogoutAsync(frank);

        Assert.Empty(await frank.CommandsAsync());
    }

    [Fact]
    public async Task APluginCommandCanListTheCommandsOfThePlayerWhoUsesIt()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(ListCommandsCommand), typeof(PingCommand));
        hotel.AddHotelCommand("ha", "%message%", "Send a message.", "command.ha");
        hotel.AddHotelCommand("about");
        var frank = (await hotel.InLobby("Frank")).Grant("command.ha");

        await hotel.SayAsync(frank, ":cmds");

        Assert.Equal(["about,cmds,ha,ping"], frank.Whispers);
    }
}
