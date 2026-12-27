using Plus.Plugin;

namespace Guide;

#region events
public sealed class Welcome(IPlayers players) : IEventHandler<PlayerLoggedIn>, IEventHandler<PlayerEnteredRoom>
{
    public async ValueTask HandleAsync(PlayerLoggedIn e, EventContext context) =>
        await e.Player.BubbleAsync($"Welcome, {e.Player.Name}. Players online: {players.Online.Count}.");

    public async ValueTask HandleAsync(PlayerEnteredRoom e, EventContext context)
    {
        if (e.Room.OwnerId == e.Player.Id) {
            await e.Player.WhisperAsync($"Welcome home to {e.Room.Name}.");
        }
    }
}
#endregion

#region whisper
public sealed class ThanksInAWhisper : IEventHandler<PlayerChatted>
{
    public async ValueTask HandleAsync(PlayerChatted e, EventContext context)
    {
        if (e.Target is { } target && e.Text.Contains("thank you", StringComparison.OrdinalIgnoreCase)) {
            await target.BubbleAsync($"{e.Player.Name} thanked you.");
        }
    }
}
#endregion
