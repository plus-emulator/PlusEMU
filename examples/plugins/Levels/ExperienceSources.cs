using Plus.Plugin;

namespace Examples.Levels;

/// <summary>Gives XP for a new text, when at least one other player is in the room to read it.</summary>
public sealed class ChatExperience(Experience experience, IPlayers players, ISettings<LevelSettings> settings)
    : IEventHandler<PlayerChatted>, IEventHandler<PlayerLoggedOut>
{
    private readonly Dictionary<PlayerId, string> _lastText = [];

    public async ValueTask HandleAsync(PlayerChatted e, EventContext context)
    {
        if (_lastText.GetValueOrDefault(e.Player.Id) == e.Text) {
            return;
        }

        _lastText[e.Player.Id] = e.Text;

        if (players.Online.Count(player => player.RoomId == e.RoomId) < 2) {
            return;
        }

        await experience.AddAsync(e.Player, settings.Value.XpPerChat);
    }

    public ValueTask HandleAsync(PlayerLoggedOut e, EventContext context)
    {
        _lastText.Remove(e.Player.Id);

        return ValueTask.CompletedTask;
    }
}

[Schedule("00:01:00")]
public sealed class TimeInRoomExperience(Experience experience, IPlayers players, ISettings<LevelSettings> settings, IPluginLog log) : IScheduledJob
{
    public async ValueTask RunAsync(CancellationToken cancellation)
    {
        foreach (var player in players.Online.Where(player => player.RoomId != null && !player.IsIdle)) {
            // A player may log out while the job runs. A call for that player throws, and the others still get their XP.
            try {
                await experience.AddAsync(player, settings.Value.XpPerMinuteInRoom);
            }
            catch (PluginCallException e) {
                log.Debug($"Skipped {player.Name}: {e.Message}");
            }
        }
    }
}
