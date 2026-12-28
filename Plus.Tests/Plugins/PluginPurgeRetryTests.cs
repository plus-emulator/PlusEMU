using System.Text.Json;
using Plus.Plugins;
using Xunit;

namespace Plus.Tests.Plugins;

/// <summary>A purge with something that cannot be deleted. It comes to its end all the same, and says what stayed.</summary>
public sealed class PluginPurgeRetryTests
{
    private const int Tries = 5;

    private static (string?, string?) Result(JsonElement answer) => (answer.Text("result"), answer.Text("reasonCode"));

    private static IEnumerable<JsonElement> NotRemoved(JsonElement status) => status.Items().Where(item => item.Text("reasonCode") == "could_not_remove");

    private static async Task AssertTheIdIsFree(PurgeHotel hotel)
    {
        hotel.Hotel.Install("echo", "on", 4);
        Assert.Equal("done", (await hotel.Hotel.Do("echo", "o9", "start", "echo", "o9")).Text("result"));
    }

    /// <summary>A purge that started before the emulator could read the list is not started a second time by the next look at the list.</summary>
    [FoundationSchemaDatabaseFact]
    public async Task OnlyOneWorkerRunsAPurge()
    {
        await using var hotel = new PurgeHotel("off");
        hotel.FillFor("echo");
        hotel.Data.Run("RENAME TABLE plugin_purges TO away");
        await hotel.Started();
        hotel.Data.Run("RENAME TABLE away TO plugin_purges");
        var stop = hotel.StopAt("before table");
        await hotel.Run();
        await stop.IsThere;

        await hotel.Hotel.Run("reload");
        await Task.Delay(1000);

        Assert.Equal(("running", "table"), ((await hotel.Ask("status", "r1")).Text("result"), (await hotel.Ask("status", "r1")).Text("step")));
        Assert.Contains("plg_echo_log", hotel.LeftOf("echo"));
        stop.GoOn();
        Assert.Equal(("done", ""), Result(await hotel.Over()));
        Assert.Empty(hotel.LeftOf("echo"));
    }
}
