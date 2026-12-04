using Plus.Plugin;

namespace Guide;

#region job
[Schedule("00:10:00")]
public sealed class ActivityPoints(IPlayers players, Points points) : IScheduledJob
{
    public async ValueTask RunAsync(CancellationToken cancellation)
    {
        foreach (var player in players.Online.Where(player => player.RoomId != null && !player.IsIdle)) {
            await points.AddAsync(player.Id, 1);
        }
    }
}
#endregion

#region rcon
[RconCommand("guide.points")]
public sealed class PointsRcon(IStorage storage) : IRconCommand
{
    public async ValueTask<string> ExecuteAsync(IReadOnlyList<string> arguments, CancellationToken cancellation)
    {
        if (arguments is not [var text] || !int.TryParse(text, out var id)) {
            return "Give one player id.";
        }

        var row = await storage.Table<PointsRow>().GetAsync(new PlayerId(id));

        return (row?.Points ?? 0).ToString(System.Globalization.CultureInfo.InvariantCulture);
    }
}
#endregion
