# Settings and texts

Settings and texts are values that the owner changes without a new build. A settings class holds numbers, switches and times. A texts class holds the texts that players see, so the owner can translate them.

<!-- sample: docs/plugins/authors/samples/Guide/Settings.cs#classes -->
```csharp
[Settings]
public sealed class GuideSettings
{
    public int PointsPerDay { get; set; } = 10;
    public bool DailyGift { get; set; } = true;
    public TimeSpan TopListEvery { get; set; } = TimeSpan.FromHours(1);
    public int BallKickPower { get; set; } = 6;
}

[Texts]
public sealed class GuideTexts
{
    public string DailyGift { get; set; } = "Here are your {points} points for today, {player}.";
    public string TopTitle { get; set; } = "The players with the most points";
}
```

- The values in the class are the defaults.
- A property of a settings class can be a `string`, `bool`, a number type, an enum or a `TimeSpan`.
- Every property of a texts class is a `string`.

## Read a value

Ask for `ISettings<T>` or `ITexts<T>` in the constructor. Read `Value` each time you need a value, so you get the current one:

<!-- sample: docs/plugins/authors/samples/Guide/Settings.cs#read -->
```csharp
public sealed class DailyGift(Points points, ISettings<GuideSettings> settings, ITexts<GuideTexts> texts, TimeProvider clock, IPluginLog log)
    : IEventHandler<PlayerLoggedIn>
{
    public async ValueTask HandleAsync(PlayerLoggedIn e, EventContext context)
    {
        var day = clock.GetUtcNow().ToString("yyyy-MM-dd");

        if (!settings.Value.DailyGift || e.Player.Data<Visits>().LastDay == day) {
            return;
        }

        e.Player.Data<Visits>().LastDay = day;
        await points.AddAsync(e.Player.Id, settings.Value.PointsPerDay);
        await e.Player.BubbleAsync(texts.Value.DailyGift.Format(new { points = settings.Value.PointsPerDay, player = e.Player.Name }));
        log.Info($"{e.Player.Name} got the daily gift.");
    }
}
```

## Placeholders in texts

A text names its placeholders, such as `{player}`. `Format` fills them from an object with the same property names: `texts.Value.DailyGift.Format(new { points, player = e.Player.Name })`. Names ignore case. A placeholder without a value stays in the text, so a translator sees the mistake. Numbers use the invariant culture, and a date is written as `2026-12-07 12:00:00`.

Named placeholders tell a translator what each value means, and the client part of a plugin uses the same idea (`%name%`). Do not use `string.Format` with `{0}` in new texts.

The emulator stores a text the first time the plugin starts. When you rename a placeholder in a later version, a text that the owner already has keeps the old name. Say so in the notes of the new version.

## Where the owner changes them

The emulator stores each value when the plugin starts for the first time, with its default:

- A setting in the table `server_settings`, with the key `plugin.<id>.<name>`.
- A text in the table `server_locale`, with the key `plugin.<id>.<name>`.

The name is the property name in snake case: `PointsPerDay` becomes `plugin.guide.points_per_day`.

To change a value, the owner changes the row and then reloads: `:update settings` in the game for settings, `:update locale` for texts. The plugin reads the new value without a restart. A value that does not fit the type is not used: the plugin keeps the default, and its log says so.

## Hear of a change

`ISettings<T>.Changed` runs on the plugin's queue after the owner changed a setting. Only a settings object whose `Value` was read once hears of changes:

<!-- sample: docs/plugins/authors/samples/Guide/GuidePlugin.cs#entry -->
```csharp
public sealed class GuidePlugin : PluginBase
{
    public override void Configure(IPluginBuilder builder) => builder.Services.AddSingleton<Points>().AddSingleton<PointsTransfer>();

    public override ValueTask StartAsync(IPluginContext context, CancellationToken cancellation)
    {
        var log = context.Services.GetRequiredService<IPluginLog>();
        var settings = context.Services.GetRequiredService<ISettings<GuideSettings>>();
        log.Info($"{context.Plugin.Id} {context.Plugin.Version} gives {settings.Value.PointsPerDay} points per day.");
        settings.Changed += () => log.Info($"Now {settings.Value.PointsPerDay} points per day.");

        return ValueTask.CompletedTask;
    }
}
```

## Test settings

In the fake hotel, `options.Settings` and `options.Texts` set the values of the owner before the start. `ChangeSettingAsync` and `ChangeText` change them later. All of them take the name in snake case:

<!-- sample: docs/plugins/authors/samples/Guide.Tests/GuideTests.cs#settings -->
```csharp
[Fact]
public async Task TheDailyGiftFollowsTheSettings()
{
    await using var hotel = await FakeHotel.StartAsync<GuidePlugin>(options => options.Settings["points_per_day"] = "25");

    var frank = await hotel.LoginAsync("Frank");
    await hotel.ChangeSettingAsync("points_per_day", "30");

    Assert.Equal("Here are your 25 points for today, Frank.", frank.Bubbles[^1].Text);
    Assert.Equal(25, (await hotel.Storage.Table<PointsRow>().GetAsync(frank.Id))!.Points);
    Assert.Equal("Now 30 points per day.", hotel.Log[^1].Message);
}
```
