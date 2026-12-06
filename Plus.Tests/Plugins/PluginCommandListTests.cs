using Plus.Plugin.Protocol;
using Plus.Plugins;
using Xunit;

namespace Plus.Tests.Plugins;

/// <summary>The call with which a plugin asks for the commands of a player. Frank (42) is online.</summary>
[Collection(nameof(PluginProcessTests))]
public sealed class PluginCommandListTests
{
    private static readonly CommandRow[] FrankMayUse =
    [
        new("about", "", "Shows the hotel."),
        new("ha", "%message%", "Send a message to the entire hotel."),
        new("top", "[count]", "Shows the best players."),
    ];

    [Fact]
    public async Task APluginGetsTheCommandsThatTheHotelAnswersForThePlayer()
    {
        await using var harness = await new PluginHarness().Add("roomer").Started();
        harness.Hotel.Online.Add(PluginHarness.Frank);
        harness.Hotel.CommandLists[42] = FrankMayUse;

        var answer = harness.RunAndRead("roomer", "room", "commands");

        Assert.Equal("3:about||Shows the hotel.;ha|%message%|Send a message to the entire hotel.;top|[count]|Shows the best players.", answer);
        Assert.Equal([42], harness.Hotel.CommandAsks);
    }

    [Fact]
    public async Task APluginGetsAnEmptyListWhenTheHotelHasNoCommandsForThePlayer()
    {
        await using var harness = await new PluginHarness().Add("roomer").Started();
        harness.Hotel.Online.Add(PluginHarness.Frank);

        Assert.Equal("0:", harness.RunAndRead("roomer", "room", "commands"));
        Assert.Equal(PluginState.Active, harness.Status("roomer").State);
    }

    [Fact]
    public async Task TheCallAnswersTheCommandsOfAnOnlinePlayerAndAnEmptyListForAnyoneElse()
    {
        var launcher = new FakeLauncher();
        await using var harness = await new PluginHarness(launcher: launcher).Add("echo").Started();
        harness.Hotel.CommandLists[42] = FrankMayUse;

        var online = await launcher.Current.CallAsync(0, CallKind.PlayerCommands, WireCodec.Encode(new CommandsQuery(42)));
        var unknown = await launcher.Current.CallAsync(0, CallKind.PlayerCommands, WireCodec.Encode(new CommandsQuery(999)));

        Assert.Equal(CallStatus.Ok, online.Status);
        Assert.Equal(FrankMayUse, WireCodec.Decode<CommandList>(online.Body).Commands);
        Assert.Equal(CallStatus.Ok, unknown.Status);
        Assert.Empty(WireCodec.Decode<CommandList>(unknown.Body).Commands);
    }

    [Fact]
    public async Task ACallWithABodyThatIsNoQuestionIsInvalid()
    {
        var launcher = new FakeLauncher();
        await using var harness = await new PluginHarness(launcher: launcher).Add("echo").Started();

        var result = await launcher.Current.CallAsync(0, CallKind.PlayerCommands, [1, 2]);

        Assert.Equal(CallStatus.Invalid, result.Status);
        Assert.Equal(PluginState.Active, harness.Status("echo").State);
    }

    [Fact]
    public void TheQuestionAndTheAnswerReadBackWhatWasWritten()
    {
        var rows = new CommandRow[] { new("ha", "%message%", "Send a message."), new("é", "", "") };

        Assert.Equal(new CommandsQuery(42), WireCodec.Decode<CommandsQuery>(WireCodec.Encode(new CommandsQuery(42))));
        Assert.Equal(rows, WireCodec.Decode<CommandList>(WireCodec.Encode(new CommandList(rows))).Commands);
        Assert.Empty(WireCodec.Decode<CommandList>(WireCodec.Encode(new CommandList([]))).Commands);
    }
}
