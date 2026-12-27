using Microsoft.Extensions.DependencyInjection;
using Plus.Plugin;
using Plus.Plugin.Testing;
using Xunit;

namespace Plus.Tests.PluginTesting;

public sealed class ChatTargets : IEventHandler<PlayerChatted>
{
    public List<string> Lines { get; } = [];

    public ValueTask HandleAsync(PlayerChatted e, EventContext context)
    {
        Lines.Add($"{e.Player.Name} {e.Kind} {e.Text} to {(e.Target is { } target ? $"{target.Id} {target.Name}" : "nobody")}");

        return ValueTask.CompletedTask;
    }
}

public sealed class FakeChatTargetTests
{
    [Fact]
    public async Task AWhisperTellsThePluginWhoItIsForAndOtherLinesHaveNoTarget()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(ChatTargets));
        var frank = await hotel.InLobby("Frank");
        var bob = await hotel.InLobby("Bob");

        await hotel.SayAsync(frank, "hello");
        await hotel.SayAsync(frank, "hello all", ChatKind.Shout);
        await hotel.SayAsync(frank, "hush", ChatKind.Whisper);
        var result = await hotel.WhisperAsync(frank, bob, "psst");

        Assert.Equal(new ChatResult(ChatOutcome.Shown, "psst", ""), result);
        Assert.Equal(["Frank Talk hello to nobody", "Frank Shout hello all to nobody", "Frank Whisper hush to nobody", $"Frank Whisper psst to {bob.Id} Bob"],
            hotel.Services.GetRequiredService<ChatTargets>().Lines);
    }

    [Fact]
    public async Task AWhisperAsksTheChatHooksAsOtherLinesDo()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(ChatTargets), typeof(NoSwearing));
        var frank = await hotel.InLobby("Frank");
        var bob = await hotel.InLobby("Bob");

        var result = await hotel.WhisperAsync(frank, bob, "darn");

        Assert.Equal(new ChatResult(ChatOutcome.Stopped, "darn", "Please be nice."), result);
        Assert.Empty(hotel.Services.GetRequiredService<ChatTargets>().Lines);
    }

    [Fact]
    public async Task TheChatEventKeepsItsFourParts()
    {
        await using var hotel = await Fake.Start<DemoPlugin>();
        var frank = await hotel.InLobby("Frank");

        var (player, room, text, kind) = new PlayerChatted(frank, Fake.Lobby.Id, "hello", ChatKind.Talk);

        Assert.Equal((frank, Fake.Lobby.Id, "hello", ChatKind.Talk), (player, room, text, kind));
    }
}
