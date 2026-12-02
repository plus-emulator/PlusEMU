using System.Text;
using Plus.Plugin;

namespace Guide;

#region table
[Table("points")]
public sealed class PointsRow
{
    [Key]
    public PlayerId PlayerId { get; set; }

    [Index]
    public long Points { get; set; }
}
#endregion

#region playerdata
[PlayerData("visits")]
public sealed class Visits
{
    public PlayerId PlayerId { get; set; }

    [MaxLength(10)]
    public string LastDay { get; set; } = "";

    public int Count { get; set; }
}

public sealed class CountVisits : IEventHandler<PlayerLoggedIn>
{
    public ValueTask HandleAsync(PlayerLoggedIn e, EventContext context)
    {
        e.Player.Data<Visits>().Count++;

        return ValueTask.CompletedTask;
    }
}
#endregion

#region top
[Command("toppoints", Description = "Shows the players with the most points")]
public sealed class TopPointsCommand(IStorage storage, IPlayers players, ITexts<GuideTexts> texts) : ICommand
{
    public async ValueTask ExecuteAsync(CommandContext context)
    {
        var rows = await storage.Table<PointsRow>().TopAsync(row => row.Points, 5);
        var names = await players.ProfilesAsync(rows.Select(row => row.PlayerId).ToList());
        var list = new StringBuilder(texts.Value.TopTitle);

        foreach (var row in rows) {
            list.Append($"\n{names.GetValueOrDefault(row.PlayerId)?.Name ?? "?"}: {row.Points}");
        }

        await context.Player.AlertAsync(list.ToString());
    }
}
#endregion

#region transaction
public sealed class PointsTransfer(IStorage storage)
{
    /// <summary>Moves points from one player to another. Both changes happen, or none.</summary>
    public ValueTask MoveAsync(PlayerId from, PlayerId to, long amount) => storage.TransactionAsync(async tables =>
    {
        var points = tables.Table<PointsRow>();

        if (await points.AddAsync(row => row.Points, -amount, from) < 0) {
            throw new InvalidOperationException("Not enough points.");
        }

        await points.AddAsync(row => row.Points, amount, to);
    });
}
#endregion
