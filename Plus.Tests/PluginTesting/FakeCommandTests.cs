using Plus.Plugin;
using Plus.Plugin.Testing;
using Xunit;

namespace Plus.Tests.PluginTesting;

[Command("ping", Description = "Answers pong")]
public sealed class PingCommand : ICommand
{
    public ValueTask ExecuteAsync(CommandContext context)
    {
        context.Reply($"pong {string.Join(",", context.Arguments)}");

        return ValueTask.CompletedTask;
    }
}

public sealed record GiftArguments(string Name, int Amount, [Rest] string Note = "");

[Command("gift", Description = "Gives duckets", Permission = "demo.gift")]
public sealed class GiftCommand(IPlayers players) : ICommand<GiftArguments>
{
    public async ValueTask ExecuteAsync(CommandContext context, GiftArguments arguments)
    {
        var target = players.Find(arguments.Name);
        context.Reply(target == null ? $"{arguments.Name} is offline." : $"{arguments.Amount} for {target.Name}: {arguments.Note}");
        await ValueTask.CompletedTask;
    }
}

[Command("Crash")]
public sealed class CrashCommand : ICommand
{
    public ValueTask ExecuteAsync(CommandContext context) => throw new InvalidOperationException("crash on purpose");
}

[Command("bad-name")]
public sealed class BadNameCommand : ICommand
{
    public ValueTask ExecuteAsync(CommandContext context) => ValueTask.CompletedTask;
}

[PermissionKey("demo.vip", Description = "A VIP of the demo")]
[PermissionKey("demo.max_pets", HasNumber = true)]
public sealed class VipCheck : IHook<PlayerChatting>
{
    public void Handle(PlayerChatting e)
    {
        if (!e.Player.Has("demo.vip") && e.Player.Number("demo.max_pets", 0) < 2) {
            e.Cancel("Only for VIPs.");
        }
    }
}

public sealed class UndeclaredKey : IHook<PlayerChatting>
{
    public void Handle(PlayerChatting e) => e.Player.Has("demo.secret");
}

[RconCommand("demo.sum")]
public sealed class SumRcon : IRconCommand
{
    public ValueTask<string> ExecuteAsync(IReadOnlyList<string> arguments, CancellationToken cancellation) =>
        ValueTask.FromResult(arguments.Sum(int.Parse).ToString(System.Globalization.CultureInfo.InvariantCulture));
}

[RconCommand("sum")]
public sealed class NamelessRcon : IRconCommand
{
    public ValueTask<string> ExecuteAsync(IReadOnlyList<string> arguments, CancellationToken cancellation) => ValueTask.FromResult("");
}

public sealed class FakeCommandTests
{
    [Fact]
    public async Task ACommandRunsAndReplies()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(PingCommand), typeof(ChatLog));
        var frank = await hotel.InLobby("Frank");

        var result = await hotel.SayAsync(frank, ":PING a b");

        Assert.Equal(ChatOutcome.Command, result.Outcome);
        Assert.Equal(["pong a,b"], frank.Whispers);
        Assert.Empty(((ChatLog)hotel.Services.GetService(typeof(ChatLog))!).Lines);
    }

    [Fact]
    public async Task ACommandWithAPermissionKeyIsChatForAPlayerWithoutTheKey()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(GiftCommand));
        var frank = await hotel.InLobby("Frank");

        Assert.Equal(new ChatResult(ChatOutcome.Shown, ":gift Ann 5", ""), await hotel.SayAsync(frank, ":gift Ann 5"));

        frank.Grant("demo.gift");
        await hotel.InLobby("Ann");
        Assert.Equal(ChatOutcome.Command, (await hotel.SayAsync(frank, ":gift ann 5 happy birthday")).Outcome);
        Assert.Equal(["5 for Ann: happy birthday"], frank.Whispers);
    }

    [Fact]
    public async Task ACommandWithWrongArgumentsShowsTheUsage()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(GiftCommand));
        var frank = (await hotel.InLobby("Frank")).Grant("demo.gift");

        await hotel.SayAsync(frank, ":gift Ann many");

        Assert.Equal(["Use it like this: :gift <name> <amount> [note]"], frank.Whispers);
    }

    [Fact]
    public async Task AFailedCommandTellsThePlayer()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(options => options.ThrowFailures = false, typeof(CrashCommand));
        var frank = await hotel.InLobby("Frank");

        await hotel.SayAsync(frank, ":crash");

        Assert.Equal(["Something went wrong with this command."], frank.Whispers);
        Assert.Equal("command crash", Assert.Single(hotel.Failures).What);
    }

    [Fact]
    public async Task ACommandWithABadNameIsNotAdded()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(BadNameCommand));
        var frank = await hotel.InLobby("Frank");

        Assert.Equal(ChatOutcome.Shown, (await hotel.SayAsync(frank, ":bad-name")).Outcome);
        Assert.Contains(hotel.Log, line => line.Level == PluginLogLevel.Warning && line.Message.StartsWith("The command 'bad-name' was not added", StringComparison.Ordinal));
    }

    [Fact]
    public async Task PermissionKeysAndNumbersAreReadInAHook()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(VipCheck));
        var frank = await hotel.InLobby("Frank");

        Assert.Equal(ChatOutcome.Stopped, (await hotel.SayAsync(frank, "hi")).Outcome);

        frank.SetNumber("demo.max_pets", 2);
        Assert.Equal(ChatOutcome.Shown, (await hotel.SayAsync(frank, "hi")).Outcome);

        frank.SetNumber("demo.max_pets", 0).Grant("demo.vip");
        Assert.Equal(ChatOutcome.Shown, (await hotel.SayAsync(frank, "hi")).Outcome);
    }

    [Fact]
    public async Task AKeyThatThePluginDidNotDeclareIsRefused()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(options => options.ThrowFailures = false, typeof(UndeclaredKey));
        var frank = await hotel.InLobby("Frank");

        await hotel.SayAsync(frank, "hi");

        Assert.Contains("did not declare the permission key 'demo.secret'", Assert.Single(hotel.Failures).Exception.Message);
    }

    [Fact]
    public async Task AnRconCommandAnswersWithItsText()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(SumRcon), typeof(NamelessRcon));

        Assert.Equal(new RconResult(true, "6"), await hotel.RconAsync("demo.sum", "1", "2", "3"));
        Assert.Contains(hotel.Log, line => line.Message.StartsWith("The RCON command 'sum' was not added", StringComparison.Ordinal));
        await Assert.ThrowsAsync<ArgumentException>(() => hotel.RconAsync("demo.sum", "1:2"));
    }

    [Fact]
    public async Task AFailedRconCommandGivesNoText()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(options => options.ThrowFailures = false, typeof(SumRcon));

        Assert.Equal(new RconResult(false, ""), await hotel.RconAsync("demo.sum", "x"));
        Assert.Equal("rcon demo.sum", Assert.Single(hotel.Failures).What);
    }
}
