# How plugin code runs

Plugin code runs in two places. Most code runs on the plugin's queue. Hooks, Wired boxes and furni interactions run on hook threads while the game waits.

## The entry class

A plugin has exactly one class that derives from `PluginBase`. The emulator makes it first. It has three methods, and each one is optional:

- `Configure` adds your own services to the plugin's container.
- `StartAsync` runs once when the plugin starts. Commands, handlers and settings are ready then.
- `StopAsync` runs before the plugin stops. The emulator saves player data after it.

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

## Classes are found on their own

You do not register handlers. The SDK reads every class in the DLL and finds them by their interfaces and attributes, such as `ICommand`, `IEventHandler<T>`, `IHook<T>` and `[Table]`. One class may implement several of these interfaces.

Each such class is made once, as a singleton. Its constructor gets what it asks for from the plugin's container:

| Service | What it gives |
|---|---|
| `IPlayers` | The players who are online, profiles, and `Actions` to give, take and change |
| `IStorage` | The plugin's tables |
| `ISettings<T>`, `ITexts<T>` | The values of a settings class or a texts class |
| `IClientMessages` | Messages to the client part |
| `IRooms`, `IFurniDirectory` | Rooms and furniture definitions. See [The rooms API](rooms.md). |
| `ICatalog` | The pages of the catalogue. See [The catalogue](catalog.md). |
| `IWordFilter` | The word filter of the hotel. See [The word filter](word-filter.md). |
| `IPluginQueue` | Work for the queue, from a hook |
| `IPluginLog` | The plugin's log |
| `IPluginContext`, `PluginInfo` | The plugin id, version and its own data folder |

A service of your own, added in `Configure`, works the same way:

<!-- sample: docs/plugins/authors/samples/Guide/GuidePlugin.cs#service -->
```csharp
/// <summary>A service of the plugin. Every class of the plugin can ask for it in its constructor.</summary>
public sealed class Points(IStorage storage)
{
    public ValueTask<long> AddAsync(PlayerId player, long amount) => storage.Table<PointsRow>().AddAsync(row => row.Points, amount, player);
}
```

## The queue

The queue runs events, commands, scheduled jobs, RCON commands and messages from the client part. It runs them one at a time, from start to end. So:

- Code on the queue needs no locks.
- Code on the queue may be `async` and may make calls, such as `WhisperAsync` or a table read.
- A slow handler holds up every other handler of the plugin. A handler that runs for 30 seconds counts as stuck, and the emulator restarts the plugin process.

## Hook threads

A hook answers a question while the game waits, for example "may this player say this line?". So a hook:

- is synchronous and short. It has 2 ms.
- makes no calls. A call fails the hook, also a call whose task the hook throws away. The build warns with `PLUS0001`.
- may read player data, settings, texts and permission keys. These are local reads.
- hands slower work to `IPluginQueue`.

Several hooks can run at the same time, also next to the queue. State that a hook shares with other code needs a lock. See [Hooks](hooks.md).

## The time

Read the time from `TimeProvider`. Take it in the constructor, like any other service. Do not read `DateTime.Now` or `DateTime.UtcNow`: a test cannot move them.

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

In the emulator, `TimeProvider` gives the real time. In the fake hotel it starts at `options.StartsAt` and moves only with `AdvanceAsync`. So a test can check what happens on the next day:

<!-- sample: docs/plugins/authors/samples/Guide.Tests/GuideTests.cs#clock -->
```csharp
[Fact]
public async Task TheDailyGiftComesAgainTheNextDay()
{
    await using var hotel = await FakeHotel.StartAsync<GuidePlugin>();
    var frank = await hotel.LoginAsync("Frank");
    await hotel.LogoutAsync(frank);
    await hotel.LoginAsync(frank);
    await hotel.LogoutAsync(frank);

    await hotel.AdvanceAsync(TimeSpan.FromDays(1));
    await hotel.LoginAsync(frank);

    Assert.Equal(20, (await hotel.Storage.Table<PointsRow>().GetAsync(frank.Id))!.Points);
}
```

For work that runs again and again, use a [scheduled job](scheduled-jobs.md), not a timer.

## Calls

A call asks the emulator to do something, such as `WhisperAsync`, `GiveCurrencyAsync` or a table write. A call that fails throws `PluginCallException`. Its `Error` says why:

| `CallError` | Meaning |
|---|---|
| `NotFound` | The player does not exist, or must be online and is not. |
| `Invalid` | A value breaks a rule, such as a motto that is too long. The message says which rule. |
| `RateLimited` | The plugin makes too many calls. |
| `Unavailable` | The hotel cannot do it now. |
| `Failed` | Something else went wrong. |

A call has 10 seconds. An exception that your handler does not catch is a failed handler: the emulator writes it to the log and goes on. See [When a plugin fails](failures.md).

What a plugin tells a player keeps its order: whispers, replies of a command, alerts, bubbles and messages to the client part arrive in the order in which the plugin sent them. Other calls can run at the same time. When the order of two other calls matters, `await` the first one before you make the second.
