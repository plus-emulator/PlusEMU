# Scheduled jobs

A scheduled job runs again and again, with a fixed time between two runs. Mark a class with `[Schedule]` and implement `IScheduledJob`:

<!-- sample: docs/plugins/authors/samples/Guide/Jobs.cs#job -->
```csharp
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
```

- The time is `hh:mm:ss`, such as `00:10:00` for 10 minutes.
- The first run is one interval after the start of the plugin.
- A job runs on the plugin's queue, so it can make calls and needs no locks.
- The shortest time is 250 ms. A shorter time counts as 250 ms.
- A run that still waits or runs is not started a second time.
- A job that throws is a failed handler. The next run still happens.

A plugin can also use normal .NET timers and tasks. Code in them does not run on the queue. It needs locks for shared state, and an error that it does not catch can end the plugin process.

## Test a job

The fake hotel has fake time. `AdvanceAsync` moves it forward and runs each job at the times it is due:

<!-- sample: docs/plugins/authors/samples/Guide.Tests/GuideTests.cs#jobs -->
```csharp
[Fact]
public async Task ActivePlayersGetAPointEveryTenMinutes()
{
    await using var hotel = await FakeHotel.StartAsync<GuidePlugin>(options => options.Settings["daily_gift"] = "false");
    var frank = await hotel.LoginAsync("Frank");
    await hotel.EnterRoomAsync(frank, Lobby);

    await hotel.AdvanceAsync(TimeSpan.FromMinutes(30));

    Assert.Equal(new RconResult(true, "3"), await hotel.RconAsync("guide.points", frank.Id.ToString()));
}
```
