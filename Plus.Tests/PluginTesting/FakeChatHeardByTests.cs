using Microsoft.Extensions.DependencyInjection;
using Plus.Plugin;
using Plus.Plugin.Testing;
using Xunit;

namespace Plus.Tests.PluginTesting;

public sealed class ChatHearers : IEventHandler<PlayerChatted>
{
    public List<PlayerId[]> Lines { get; } = [];

    public ValueTask HandleAsync(PlayerChatted e, EventContext context)
    {
        Lines.Add([.. e.HeardBy.OrderBy(id => id.Value)]);

        return ValueTask.CompletedTask;
    }
}

public sealed class FakeChatHeardByTests
{
    private static readonly RoomInfo Garden = new(new(8), "Garden", new(1), "Owner");

    [Theory]
    [InlineData(ChatKind.Talk)]
    [InlineData(ChatKind.Shout)]
    public async Task ATalkOrShoutIsHeardByEveryPlayerInTheRoomOfTheSpeaker(ChatKind kind)
    {
        await using var hotel = await Start();
        var frank = await hotel.InLobby("Frank");
        var bob = await hotel.InLobby("Bob");
        var carol = await hotel.LoginAsync("Carol");
        await hotel.EnterRoomAsync(carol, Garden);
        await hotel.LoginAsync("Dave");

        await hotel.SayAsync(frank, "hello", kind);

        Assert.Equal(Ids(frank, bob), Assert.Single(Lines(hotel)));
    }

    [Fact]
    public async Task AWhisperIsHeardByTheSenderAndTheTarget()
    {
        await using var hotel = await Start();
        var frank = await hotel.InLobby("Frank");
        var bob = await hotel.InLobby("Bob");
        await hotel.InLobby("Carol");

        await hotel.WhisperAsync(frank, bob, "psst");

        Assert.Equal(Ids(frank, bob), Assert.Single(Lines(hotel)));
    }

    [Fact]
    public async Task AWhisperToYourselfIsHeardByYouOnce()
    {
        await using var hotel = await Start();
        var frank = await hotel.InLobby("Frank");

        await hotel.WhisperAsync(frank, frank, "psst");

        Assert.Equal(Ids(frank), Assert.Single(Lines(hotel)));
    }

    [Fact]
    public async Task AWhisperWithoutATargetIsHeardByTheSenderOnly()
    {
        await using var hotel = await Start();
        var frank = await hotel.InLobby("Frank");
        await hotel.InLobby("Bob");

        await hotel.SayAsync(frank, "hush", ChatKind.Whisper);

        Assert.Equal(Ids(frank), Assert.Single(Lines(hotel)));
    }

    [Theory]
    [InlineData(ChatKind.Talk)]
    [InlineData(ChatKind.Shout)]
    public async Task ATestCanNameThePlayersWhoHearALineAndTheSpeakerIsAdded(ChatKind kind)
    {
        await using var hotel = await Start();
        var frank = await hotel.InLobby("Frank");
        var bob = await hotel.InLobby("Bob");
        await hotel.InLobby("Carol");

        var result = await hotel.SayAsync(frank, "hello", kind, [bob]);

        Assert.Equal(new ChatResult(ChatOutcome.Shown, "hello", ""), result);
        Assert.Equal(Ids(frank, bob), Assert.Single(Lines(hotel)));
    }

    [Fact]
    public async Task ASpeakerWhoIsNamedAsAHearerIsNotAddedTwice()
    {
        await using var hotel = await Start();
        var frank = await hotel.InLobby("Frank");
        var bob = await hotel.InLobby("Bob");

        await hotel.SayAsync(frank, "hello", ChatKind.Talk, [bob, frank]);

        Assert.Equal(Ids(frank, bob), Assert.Single(Lines(hotel)));
    }

    [Fact]
    public async Task ALineThatNoOtherPlayerHearsIsStillHeardByTheSpeaker()
    {
        await using var hotel = await Start();
        var frank = await hotel.InLobby("Frank");
        await hotel.InLobby("Bob");

        await hotel.SayAsync(frank, "hello", ChatKind.Talk, []);

        Assert.Equal(Ids(frank), Assert.Single(Lines(hotel)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AHearerWhoIsNotInTheRoomOfTheSpeakerIsRefused(bool inAnotherRoom)
    {
        await using var hotel = await Start();
        var frank = await hotel.InLobby("Frank");
        var carol = await hotel.LoginAsync("Carol");

        if (inAnotherRoom) {
            await hotel.EnterRoomAsync(carol, Garden);
        }

        await Assert.ThrowsAsync<ArgumentException>(() => hotel.SayAsync(frank, "hello", ChatKind.Talk, [carol]));

        Assert.Empty(Lines(hotel));
    }

    [Fact]
    public async Task AChatEventThatATestMakesItselfWasHeardByNobody()
    {
        await using var hotel = await Start();
        var frank = await hotel.InLobby("Frank");

        Assert.Empty(new PlayerChatted(frank, Fake.Lobby.Id, "hello", ChatKind.Talk).HeardBy);
    }

    private static Task<FakeHotel> Start() => Fake.Start<DemoPlugin>(typeof(ChatHearers));

    private static List<PlayerId[]> Lines(FakeHotel hotel) => hotel.Services.GetRequiredService<ChatHearers>().Lines;

    private static PlayerId[] Ids(params FakePlayer[] players) => [.. players.Select(player => player.Id).OrderBy(id => id.Value)];
}
