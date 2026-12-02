using Plus.Plugin;

namespace Guide;

#region events
public sealed class Welcome(IPlayers players) : IEventHandler<PlayerLoggedIn>, IEventHandler<PlayerEnteredRoom>
{
    public async ValueTask HandleAsync(PlayerLoggedIn e, EventContext context) =>
        await e.Player.WhisperAsync($"Welcome, {e.Player.Name}. {players.Online.Count} players are online.");

    public async ValueTask HandleAsync(PlayerEnteredRoom e, EventContext context)
    {
        if (e.Room.OwnerId == e.Player.Id) {
            await e.Player.WhisperAsync($"Welcome home to {e.Room.Name}.");
        }
    }
}
#endregion
