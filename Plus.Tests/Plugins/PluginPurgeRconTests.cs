using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Plus.Communication.RCON;
using Plus.Communication.RCON.Commands.Hotel;
using Plus.Plugins;
using Xunit;

namespace Plus.Tests.Plugins;

/// <summary>A whole purge as Plus Manager asks for it: over the RCON command, on a real database with the connection options of the emulator.</summary>
public sealed class PluginPurgeRconTests
{
    private static (string?, string?) Result(JsonElement answer) => (answer.Text("result"), answer.Text("reasonCode"));

    /// <summary>Runs one command. Every answer has to be an object with the status "ok".</summary>
    private static async Task<JsonElement> Ask(PurgeHotel hotel, params string[] words)
    {
        var command = new PluginsCommand(new ManagerService(() => hotel.Hotel.Harness.Manager), new MalformedPacketTests.RecordingLogger<PluginsCommand>(LogLevel.Trace),
            Options.Create(new RconConfiguration { Secret = "0123456789abcdef0123456789abcdef" }));
        var outcome = await command.Execute(["purge", "echo", .. words]);
        Assert.Equal("ok", outcome.Code);

        return JsonSerializer.SerializeToElement(outcome.Result);
    }

    private static async Task<JsonElement> Over(PurgeHotel hotel, string removal)
    {
        JsonElement status = default;
        await PluginHarness.Until(() => (status = Ask(hotel, "status", removal).Result).Text("result") != "running", "the purge is over");

        return status;
    }

    [FoundationSchemaDatabaseFact]
    public async Task APlanCanBeReadAndCancelledAndALaterOneRunsToItsEnd()
    {
        await using var hotel = await PluginPurgeRunTests.Full();
        var before = hotel.LeftOf("echo");

        Assert.Equal(("planned", ""), Result(await Ask(hotel, "plan", "3", "r1")));
        Assert.Equal(("planned", ""), Result(await Ask(hotel, "status", "r1")));
        Assert.Equal(("cancelled", "purge_cancelled"), Result(await Ask(hotel, "cancel", "r1")));
        Assert.Equal(("cancelled", "purge_cancelled"), Result(await Ask(hotel, "status", "r1")));
        Assert.Equal(before, hotel.LeftOf("echo"));

        var plan = await Ask(hotel, "plan", "3", "r2");
        Assert.Equal(("running", ""), Result(await Ask(hotel, "run", "r2", plan.Text("code")!)));

        PluginPurgeRunTests.AssertGone(hotel, await Over(hotel, "r2"));
        Assert.Equal(("cancelled", "purge_cancelled"), Result(await Ask(hotel, "status", "r1")));
    }

    /// <summary>The owner takes a delete in 7 days back, removes the plugin again later, and the data goes on the day of the second one.</summary>
    [FoundationSchemaDatabaseFact]
    public async Task ADeleteThatWasTakenBackDoesNotStopALaterOneOfTheSameInstallation()
    {
        var clock = new FakeTimeProvider(new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        await using var hotel = await PluginPurgeRunTests.Full(clock);
        var first = await Ask(hotel, "plan", "3", "r1");
        clock.Advance(TimeSpan.FromDays(3));
        Assert.Equal("cancelled", (await Ask(hotel, "cancel", "r1")).Text("result"));
        clock.Advance(TimeSpan.FromDays(7));
        await hotel.StartAnother();

        var second = await Ask(hotel, "plan", "3", "r2");
        Assert.Equal(("cancelled", "purge_cancelled"), Result(await Ask(hotel, "run", "r1", first.Text("code")!)));
        Assert.Equal(("refused", "code_wrong"), Result(await Ask(hotel, "run", "r2", first.Text("code")!)));
        Assert.Equal(("running", ""), Result(await Ask(hotel, "run", "r2", second.Text("code")!)));

        PluginPurgeRunTests.AssertGone(hotel, await Over(hotel, "r2"));
    }

    /// <summary>A plan that waits for its day has a code that is too old by then. The same number gets a new one.</summary>
    [FoundationSchemaDatabaseFact]
    public async Task APlanWhoseCodeIsTooOldIsMadeAgainWithTheSameNumber()
    {
        var clock = new FakeTimeProvider(new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        await using var hotel = await PluginPurgeRunTests.Full(clock);
        var first = await Ask(hotel, "plan", "3", "r1");
        clock.Advance(TimeSpan.FromMinutes(5));
        await hotel.StartAnother();
        clock.Advance(TimeSpan.FromDays(7));

        Assert.Equal(("refused", "code_old"), Result(await Ask(hotel, "run", "r1", first.Text("code")!)));
        var again = await Ask(hotel, "plan", "3", "r1");
        clock.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal(("running", ""), Result(await Ask(hotel, "run", "r1", again.Text("code")!)));

        PluginPurgeRunTests.AssertGone(hotel, await Over(hotel, "r1"));
    }
}
