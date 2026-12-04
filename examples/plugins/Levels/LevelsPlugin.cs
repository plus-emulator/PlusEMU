using Microsoft.Extensions.DependencyInjection;
using Plus.Plugin;

namespace Examples.Levels;

public sealed class LevelsPlugin : PluginBase
{
    public override void Configure(IPluginBuilder builder) => builder.Services.AddSingleton<Experience>();
}

[PlayerData("progress")]
public sealed class LevelData
{
    public PlayerId PlayerId { get; set; }

    [Index]
    public long Xp { get; set; }
}

[Settings]
public sealed class LevelSettings
{
    public int XpPerChat { get; set; } = 5;
    public int XpPerMinuteInRoom { get; set; } = 10;
    public int XpPerLevel { get; set; } = 1000;
    public int CreditsPerLevel { get; set; } = 100;
    public int TopListSize { get; set; } = 10;
}

[Texts]
public sealed class LevelTexts
{
    public string YourLevel { get; set; } = "You are level {level}. You need {xp} more XP for the next level.";
    public string LevelUp { get; set; } = "Well done! You reached level {level}.";
    public string TopTitle { get; set; } = "The players with the highest level";
    public string TopLine { get; set; } = "{place}. {player} - level {level}";
}

public sealed class Experience(IPlayers players, ISettings<LevelSettings> settings, ITexts<LevelTexts> texts)
{
    public int LevelOf(long xp) => (int)(xp / settings.Value.XpPerLevel) + 1;

    public long XpToNextLevel(long xp) => settings.Value.XpPerLevel - xp % settings.Value.XpPerLevel;

    public async ValueTask AddAsync(IPlayer player, long amount)
    {
        var data = player.Data<LevelData>();
        var before = LevelOf(data.Xp);
        data.Xp += amount;
        var after = LevelOf(data.Xp);

        for (var level = before + 1; level <= after; level++) {
            if (settings.Value.CreditsPerLevel > 0) {
                await players.Actions.GiveCurrencyAsync(player.Id, Currency.Credits, settings.Value.CreditsPerLevel, OnceKey.Forever($"level:{player.Id}:{level}"));
            }

            await TellAsync(player, texts.Value.LevelUp.Format(new { level }));
        }
    }

    /// <summary>A player who just left cannot get the whisper. The level and its credits stay.</summary>
    private static async ValueTask TellAsync(IPlayer player, string text)
    {
        try {
            await player.WhisperAsync(text);
        }
        catch (PluginCallException) {
        }
    }
}
