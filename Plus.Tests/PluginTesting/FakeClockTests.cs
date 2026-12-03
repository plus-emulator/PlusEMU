using Plus.Plugin;
using Plus.Plugin.Testing;
using Xunit;

namespace Plus.Tests.PluginTesting;

public sealed class SaysTheTime(TimeProvider clock, IPluginLog log) : IEventHandler<PlayerLoggedIn>
{
    public ValueTask HandleAsync(PlayerLoggedIn e, EventContext context)
    {
        log.Info(clock.GetUtcNow().ToString("O"));

        return ValueTask.CompletedTask;
    }
}

public sealed class FakeClockTests
{
    [Fact]
    public async Task ThePluginReadsTheStartTimeFromTimeProvider()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(options => options.StartsAt = new(2030, 1, 2, 3, 4, 5, TimeSpan.Zero), typeof(SaysTheTime));

        await hotel.LoginAsync("Anna");

        Assert.Equal("2030-01-02T03:04:05.0000000+00:00", Assert.Single(hotel.Log).Message);
    }

    [Fact]
    public async Task AdvanceMovesTheTimeThePluginReads()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(SaysTheTime));
        var anna = await hotel.LoginAsync("Anna");
        await hotel.LogoutAsync(anna);

        await hotel.AdvanceAsync(TimeSpan.FromDays(1));
        await hotel.LoginAsync(anna);

        Assert.Equal(["2026-12-07T12:00:00.0000000+00:00", "2026-12-08T12:00:00.0000000+00:00"], hotel.Log.Select(line => line.Message));
    }

    [Fact]
    public async Task TheClockCountsTimestampsInFakeTime()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(SaysTheTime));
        var clock = (TimeProvider)hotel.Services.GetService(typeof(TimeProvider))!;
        var start = clock.GetTimestamp();

        await hotel.AdvanceAsync(TimeSpan.FromMinutes(3));

        Assert.Equal(TimeSpan.FromMinutes(3), clock.GetElapsedTime(start));
    }
}
