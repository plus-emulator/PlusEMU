using System.Text;
using Plus.Communication.Packets.Outgoing;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Rooms.Chat.Commands;
using Plus.Plugin.Protocol;
using Plus.Plugins;
using Xunit;

namespace Plus.Tests;

// The commands that a player may use: the one rule for the chat command :commands and for plugins. Player 7 is online, player 8 is not.
public partial class PlacedFurniRoomTests
{
    private static readonly ListedCommand[] HotelList =
    [
        new("zoom", "<size>", "Changes the zoom.", "command.zoom"),
        new("about", "", "Shows the hotel.", ""),
        new("hal", "%link% %message%", "Send a message to the entire hotel, with a link.", "command.hal"),
        new("ban", "<name> [reason]", "Bans a user.", "command.ban"),
        new("pickall", "", "Picks up all furni.", "command.pickall"),
        new("ha", "%message%", "Send a message to the entire hotel.", "command.ha"),
        new("kick", "<name>", "Kicks a user.", "command.kick"),
        new("dance", "[id]", "Starts a dance.", ""),
        new("mute", "<name> <minutes>", "Mutes a user.", "command.mute"),
    ];

    private static IEnumerable<(string Key, string Parameters, string Description)> Described(IEnumerable<ICommandBase> commands) =>
        commands.Select(command => (command.Key, command.Parameters, command.Description));

    [Fact]
    public void ThePlayerGetsOnlyTheCommandsWithoutAKeyOrWithAKeyOfTheRank()
    {
        Allow("command.zoom", "command.hal", "command.ha", "command.pickall");
        var commands = HotelCommands(HotelList);

        Assert.Equal(
        [
            ("about", "", "Shows the hotel."),
            ("dance", "[id]", "Starts a dance."),
            ("ha", "%message%", "Send a message to the entire hotel."),
            ("hal", "%link% %message%", "Send a message to the entire hotel, with a link."),
            ("pickall", "", "Picks up all furni."),
            ("zoom", "<size>", "Changes the zoom."),
        ], Described(commands.CommandsFor(_client)));
    }

    [Fact]
    public void ThePlayerWithoutKeysGetsOnlyTheCommandsWithoutAKey()
    {
        Allow();
        var commands = HotelCommands(HotelList);

        Assert.Equal(["about", "dance"], commands.CommandsFor(_client).Select(command => command.Key));
    }

    [Fact]
    public void TheCommandsAreSortedByKeyInOrdinalOrder()
    {
        Allow();
        var commands = HotelCommands(new ListedCommand("ab", "", "", ""), new ListedCommand("a_b", "", "", ""), new ListedCommand("a1", "", "", ""), new ListedCommand("a", "", "", ""));

        Assert.Equal(["a", "a1", "a_b", "ab"], commands.CommandsFor(_client).Select(command => command.Key));
    }

    [Fact]
    public void APluginCommandIsListedWithItsUsageAndDescriptionUntilItIsRemoved()
    {
        Allow("levels.top");
        var commands = HotelCommands(new ListedCommand("about", "", "Shows the hotel.", ""));
        var bridge = HotelBridge(commands);

        Assert.True(bridge.TryAddCommand("levels", new("top", "Shows the best players.", "[count]", "levels.top"), out _));
        Assert.True(bridge.TryAddCommand("levels", new("reset", "Resets the levels.", "<name>", "levels.admin"), out _));
        Assert.True(bridge.TryAddCommand("levels", new("rank", "Shows your rank.", "", ""), out _));

        Assert.Equal(
        [
            ("about", "", "Shows the hotel."),
            ("rank", "", "Shows your rank."),
            ("top", "[count]", "Shows the best players."),
        ], Described(commands.CommandsFor(_client)));

        bridge.RemoveCommand("levels", "top");
        bridge.RemoveCommand("levels", "rank");

        Assert.Equal(["about"], commands.CommandsFor(_client).Select(command => command.Key));
    }

    [Fact]
    public void ThePluginCallGetsTheSameCommandsAsRowsForAPlayerWhoIsOnline()
    {
        Allow("command.ha", "levels.top");
        var commands = HotelCommands(HotelList);
        var bridge = HotelBridge(commands);
        bridge.TryAddCommand("levels", new("top", "Shows the best players.", "[count]", "levels.top"), out _);

        Assert.Equal(
        [
            new CommandRow("about", "", "Shows the hotel."),
            new CommandRow("dance", "[id]", "Starts a dance."),
            new CommandRow("ha", "%message%", "Send a message to the entire hotel."),
            new CommandRow("top", "[count]", "Shows the best players."),
        ], ((IPluginEnvironment)bridge).CommandsOf(7));
    }

    [Theory]
    [InlineData(8)]
    [InlineData(0)]
    [InlineData(-3)]
    public void ThePluginCallGetsNoCommandsForAPlayerWhoIsNotOnline(int playerId)
    {
        Allow("command.ha");
        var bridge = HotelBridge(HotelCommands(HotelList));

        Assert.Empty(((IPluginEnvironment)bridge).CommandsOf(playerId));
    }

    [Fact]
    public async Task TheChatCommandListShowsTheAllowedCommandsInKeyOrder()
    {
        EnterAsOwner();
        Allow("command.zoom", "command.hal", "command.ha", "command.pickall");
        var commands = HotelCommands(HotelList);
        _client.Packets.Clear();

        Assert.True(await commands.Parse(_client, ":commands"));

        var packet = _client.Packets.Single(packet => packet.Header == ServerPacketHeader.MOTDNotificationComposer);
        var lines = Encoding.UTF8.GetString(packet.Body, 6, packet.Body.Length - 6).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(
        [
            "This is the list of commands you have available:",
            ":about - Shows the hotel.",
            ":dance [id] - Starts a dance.",
            ":ha %message% - Send a message to the entire hotel.",
            ":hal %link% %message% - Send a message to the entire hotel, with a link.",
            ":pickall - Picks up all furni.",
            ":zoom <size> - Changes the zoom.",
        ], lines);
    }

    private sealed class ListedCommand(string key, string parameters, string description, string permission) : IChatCommand
    {
        public string Key => key;
        public string Parameters => parameters;
        public string Description => description;
        public string Permission => permission;

        public void Execute(GameClient session, Plus.HabboHotel.Rooms.Room room, string[] arguments) { }
    }
}
