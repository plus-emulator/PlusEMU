using Microsoft.Extensions.DependencyInjection;
using Plus.Plugin;
using Plus.Plugin.Testing;
using Xunit;

namespace Plus.Tests.PluginTesting;

public sealed class Clock
{
    public string Name => "clock";
}

public sealed class ServicePlugin : PluginBase
{
    public List<string> Steps { get; } = [];

    public override void Configure(IPluginBuilder builder)
    {
        Steps.Add($"configure {builder.Plugin.Id}");
        builder.Services.AddSingleton<Clock>();
    }

    public override ValueTask StartAsync(IPluginContext context, CancellationToken cancellation)
    {
        Steps.Add($"start {context.Services.GetRequiredService<Clock>().Name}");

        return ValueTask.CompletedTask;
    }

    public override ValueTask StopAsync(CancellationToken cancellation)
    {
        Steps.Add("stop");

        return ValueTask.CompletedTask;
    }
}

public sealed class UsesClock(Clock clock, IPluginLog log) : IEventHandler<PlayerLoggedIn>
{
    public ValueTask HandleAsync(PlayerLoggedIn e, EventContext context)
    {
        log.Info($"{e.Player.Name} at the {clock.Name}");

        return ValueTask.CompletedTask;
    }
}

public sealed class FakeStartTests
{
    [Fact]
    public async Task ThePluginIsConfiguredStartedAndStopped()
    {
        var hotel = await Fake.Start<ServicePlugin>(typeof(UsesClock));
        var plugin = (ServicePlugin)hotel.Instance;

        await hotel.LoginAsync("Frank");
        await hotel.StopAsync();

        Assert.Equal(["configure demo", "start clock", "stop"], plugin.Steps);
        Assert.Equal(new LogLine(PluginLogLevel.Info, "Frank at the clock"), Assert.Single(hotel.Log));
        Assert.Equal("demo", hotel.Plugin.Id);
    }

    [Fact]
    public async Task AnIdThatTheEmulatorRefusesStopsTheStart()
    {
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => FakeHotel.StartAsync<DemoPlugin>(options => options.PluginId = "Admin"));

        Assert.Contains("An id has 3 to 24 lower-case letters and digits", error.Message);
        await Assert.ThrowsAsync<InvalidOperationException>(() => FakeHotel.StartAsync<DemoPlugin>(options => options.PluginId = "admin"));
    }

    [Fact]
    public async Task APluginWithoutAnIdNeedsAManifest()
    {
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => FakeHotel.StartAsync<DemoPlugin>(options => options.Classes = []));

        Assert.Contains("plugin.json", error.Message);
    }
}

[WiredCondition("demo_always")]
public sealed class AlwaysCondition(IPlayers players) : IWiredCondition
{
    public bool Check(WiredHook hook) => players.Online.Count >= 0;
}

public sealed class FakeWiredBoxTests
{
    [Fact]
    public async Task AWiredBoxIsInThePluginContainerSoATestCanCallIt()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(AlwaysCondition));

        var box = (AlwaysCondition?)hotel.Services.GetService(typeof(AlwaysCondition));

        Assert.NotNull(box);
        Assert.True(box.Check(new(new(1), new([], "", [], TimeSpan.Zero), new("", "", GameTeam.None, 0, "", 0), null, null, [], [], [], [], false, [])));
    }
}
