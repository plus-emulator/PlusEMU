using System.Text;
using Plus.Plugin;

namespace Examples.Levels;

[Command("level", Description = "Shows your level")]
public sealed class LevelCommand(Experience experience, ITexts<LevelTexts> texts) : ICommand
{
    public ValueTask ExecuteAsync(CommandContext context)
    {
        var xp = context.Player.Data<LevelData>().Xp;
        context.Reply(texts.Value.YourLevel.Format(new { level = experience.LevelOf(xp), xp = experience.XpToNextLevel(xp) }));

        return ValueTask.CompletedTask;
    }
}

[Command("toplevels", Description = "Shows the players with the highest level")]
public sealed class TopLevelsCommand(Experience experience, IStorage storage, IPlayers players, ISettings<LevelSettings> settings, ITexts<LevelTexts> texts)
    : ICommand
{
    public async ValueTask ExecuteAsync(CommandContext context)
    {
        var rows = await storage.Table<LevelData>().TopAsync(row => row.Xp, settings.Value.TopListSize);
        var profiles = await players.ProfilesAsync(rows.Select(row => row.PlayerId).ToList());
        var list = new StringBuilder(texts.Value.TopTitle);

        for (var i = 0; i < rows.Count; i++) {
            var name = profiles.GetValueOrDefault(rows[i].PlayerId)?.Name ?? "?";
            list.Append('\n').Append(texts.Value.TopLine.Format(new { place = i + 1, player = name, level = experience.LevelOf(rows[i].Xp) }));
        }

        await context.Player.AlertAsync(list.ToString());
    }
}
