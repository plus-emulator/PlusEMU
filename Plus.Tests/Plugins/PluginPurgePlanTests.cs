using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Time.Testing;
using Plus.Plugins;
using Xunit;

namespace Plus.Tests.Plugins;

/// <summary><c>plugins purge &lt;id&gt; plan</c> and <c>cancel</c>: the plan is written down and changes nothing else.</summary>
public sealed class PluginPurgePlanTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    private static (string?, string?) Result(JsonElement answer) => (answer.Text("result"), answer.Text("reasonCode"));

    [FoundationSchemaDatabaseFact]
    public async Task APlanNamesEverythingAndChangesNothing()
    {
        await using var hotel = new PurgeHotel("off");
        hotel.FillFor("echo");
        hotel.Furniture("echo_lamp");
        hotel.Furniture("echo_old", install: null);
        await hotel.Started();
        var before = hotel.LeftOf("echo");
        var estimate = await hotel.Ask("estimate");

        var plan = await hotel.Ask("plan", "3", "r-1");

        Assert.Equal(("planned", ""), Result(plan));
        Assert.Equal(("echo", "r-1", 3L, false), (plan.Text("id"), plan.Text("removal"), plan.GetProperty("install").GetInt64(), plan.GetProperty("begun").GetBoolean()));
        Assert.Matches("^[0-9a-f]{32}$", plan.Text("code"));
        Assert.Equal(300, plan.GetProperty("codeSeconds").GetInt32());
        Assert.Equal(estimate.GetProperty("totals").GetRawText(), plan.GetProperty("totals").GetRawText());
        Assert.Equal(Names(estimate), Names(plan));
        Assert.Equal(before, hotel.LeftOf("echo"));

        var status = await hotel.Ask("status", "r-1");
        Assert.Equal(("planned", "", ""), (status.Text("result"), status.Text("reasonCode"), status.Text("code")));
        Assert.Equal(Names(plan), Names(status));
        Assert.Equal("no_record", status.Item("furniture", "echo_old").Text("reasonCode"));

        static string[] Names(JsonElement answer) => answer.Items().Select(item => $"{item.Text("kind")} {item.Text("name")} {item.GetProperty("count")} {item.Text("action")} {item.Uses()}").ToArray();
    }

    [FoundationSchemaDatabaseFact]
    public async Task OnlyTheHashOfTheCodeIsKept()
    {
        await using var hotel = await new PurgeHotel("off").Started();

        var code = (await hotel.Ask("plan", "3", "r1")).Text("code")!;
        var again = (await hotel.Ask("plan", "3", "r1")).Text("code")!;

        Assert.NotEqual(code, again);
        Assert.Equal(SHA256.HashData(Encoding.ASCII.GetBytes(again)), hotel.Data.Read<byte[]>("SELECT code_hash FROM plugin_purges"));
        var row = hotel.Data.Read<string>("SELECT CONCAT_WS(' ', plugin_id, removal, install, state, reason_code, reason, totals) FROM plugin_purges");
        Assert.DoesNotContain(again, row);
    }

    [FoundationSchemaDatabaseFact]
    public async Task APluginThatRunsGetsNoPlan()
    {
        await using var hotel = await new PurgeHotel().Started();
        await hotel.Hotel.Harness.WaitFor("echo", PluginState.Active);

        Assert.Equal(("refused", "not_switched_off"), Result(await hotel.Ask("plan", "3", "r1")));
        hotel.Hotel.List("echo", "off", 3);
        Assert.Equal(("refused", "plugin_runs"), Result(await hotel.Ask("plan", "3", "r1")));
        Assert.Equal("unknown", (await hotel.Ask("status", "r1")).Text("result"));

        await hotel.Hotel.Do("echo", "s1", "stop", "echo", "s1");
        Assert.Equal(("planned", ""), Result(await hotel.Ask("plan", "3", "r1")));
    }

    [FoundationSchemaDatabaseFact]
    public async Task APlanNeedsTheNumberOfTheInstallation()
    {
        await using var hotel = await new PurgeHotel("off").Started();

        Assert.Equal(("refused", "list_other_installation"), Result(await hotel.Ask("plan", "2", "r1")));
        Assert.Equal(("refused", "list_other_installation"), Result(await hotel.Ask("plan", "4", "r1")));

        hotel.Hotel.PutFiles("echo", install: 4);
        Assert.Equal(("refused", "other_marker"), Result(await hotel.Ask("plan", "3", "r1")));

        Directory.Delete(hotel.Hotel.Folder("echo"), recursive: true);
        Assert.Equal(("planned", ""), Result(await hotel.Ask("plan", "3", "r1")));
        Assert.Equal(0, hotel.Data.Read<int>("SELECT COUNT(*) FROM plugin_purges WHERE install <> 3"));
    }

    [FoundationSchemaDatabaseFact]
    public async Task WithoutAStartListThatNamesThePluginThereIsNoPlan()
    {
        await using var hotel = await new PurgeHotel("off").Started();
        hotel.FillFor("guide");

        Assert.Equal(("refused", "list_not_named"), Result(await hotel.Hotel.Ask("purge", "guide", "plan", "1", "r1")));
        hotel.Hotel.WriteList("{ broken");
        Assert.Equal(("refused", "list_broken"), Result(await hotel.Ask("plan", "3", "r1")));
        File.Delete(hotel.Hotel.StartList);
        Assert.Equal(("refused", "list_missing"), Result(await hotel.Ask("plan", "3", "r1")));
    }

    [FoundationSchemaDatabaseFact]
    public async Task ABlockedPluginCanBePlanned()
    {
        await using var hotel = await new PurgeHotel("blocked").Started();

        Assert.Equal(("planned", ""), Result(await hotel.Ask("plan", "3", "r1")));
    }

    [FoundationSchemaDatabaseFact]
    public async Task ACancelledUninstallNeverGetsAPlanAgain()
    {
        await using var hotel = new PurgeHotel("off");
        hotel.FillFor("echo");
        await hotel.Started();
        var before = hotel.LeftOf("echo");
        var code = (await hotel.Ask("plan", "3", "r1")).Text("code")!;

        Assert.Equal(("cancelled", "purge_cancelled"), Result(await hotel.Ask("cancel", "r1")));

        // Install again goes on with the same number, and the plugin happens to be off later.
        hotel.Hotel.List("echo", "on", 3);
        await hotel.Hotel.Do("echo", "o1", "start", "echo", "o1");
        hotel.Hotel.List("echo", "off", 3);
        await hotel.Hotel.Do("echo", "o2", "stop", "echo", "o2");

        Assert.Equal(("cancelled", "purge_cancelled"), Result(await hotel.Ask("run", "r1", code)));
        Assert.Equal(("cancelled", "purge_cancelled"), Result(await hotel.Ask("plan", "3", "r1")));
        Assert.Equal(("cancelled", "purge_cancelled"), Result(await hotel.Ask("cancel", "r1")));
        Assert.Equal(("cancelled", "purge_cancelled"), Result(await hotel.Ask("status", "r1")));
        Assert.Equal(before, hotel.LeftOf("echo"));
        Assert.Equal(("planned", ""), Result(await hotel.Ask("plan", "3", "r2")));
    }

    [FoundationSchemaDatabaseFact]
    public async Task ACancelThatComesBeforeItsPlanHoldsToo()
    {
        await using var hotel = await new PurgeHotel("off").Started();

        Assert.Equal(("cancelled", "purge_cancelled"), Result(await hotel.Ask("cancel", "r1")));

        Assert.Equal(("cancelled", "purge_cancelled"), Result(await hotel.Ask("plan", "3", "r1")));
    }

    [FoundationSchemaDatabaseFact]
    public async Task ALaterUninstallEndsThePlanBeforeIt()
    {
        await using var hotel = await new PurgeHotel("off").Started();
        var code = (await hotel.Ask("plan", "3", "r1")).Text("code")!;

        await hotel.Ask("plan", "3", "r2");

        Assert.Equal(("cancelled", "purge_replaced"), Result(await hotel.Ask("status", "r1")));
        Assert.Equal(("cancelled", "purge_replaced"), Result(await hotel.Ask("run", "r1", code)));
        Assert.Equal(("planned", ""), Result(await hotel.Ask("status", "r2")));
    }

    [FoundationSchemaDatabaseFact]
    public async Task ThePlanAndACancelLiveThroughARestart()
    {
        await using var hotel = new PurgeHotel("off");
        hotel.FillFor("echo");
        await hotel.Started();
        await hotel.Ask("cancel", "r1");
        var plan = await hotel.Ask("plan", "3", "r2");
        await hotel.Hotel.Harness.Manager.StopAsync();

        await hotel.Hotel.Harness.NewManager().StartAsync();

        Assert.Equal(("cancelled", "purge_cancelled"), Result(await hotel.Ask("status", "r1")));
        var status = await hotel.Ask("status", "r2");
        Assert.Equal(("planned", ""), Result(status));
        Assert.NotEqual(plan.Text("boot"), status.Text("boot"));
        Assert.Equal(plan.GetProperty("totals").GetRawText(), status.GetProperty("totals").GetRawText());
    }

    [FoundationSchemaDatabaseFact]
    public async Task APlanThatTheOwnerDidNotAskForIsUnknown()
    {
        await using var hotel = await new PurgeHotel("off").Started();

        Assert.Equal(("unknown", "purge_unknown"), Result(await hotel.Ask("status", "r1")));
        Assert.Equal(("unknown", "purge_unknown"), Result(await hotel.Ask("run", "r1", "0123456789abcdef0123456789abcdef")));
    }

    [FoundationSchemaDatabaseFact]
    public async Task TheCodeHoldsForFiveMinutesAndFitsOnePlan()
    {
        var clock = new FakeTimeProvider(Now);
        await using var hotel = new PurgeHotel("off", clock);
        hotel.FillFor("echo");
        await hotel.Started();
        var before = hotel.LeftOf("echo");
        var first = (await hotel.Ask("plan", "3", "r1")).Text("code")!;
        var second = (await hotel.Ask("plan", "3", "r1")).Text("code")!;

        Assert.Equal(("refused", "code_wrong"), Result(await hotel.Ask("run", "r1", first)));
        Assert.Equal(("refused", "code_wrong"), Result(await hotel.Ask("run", "r1", second[..31])));
        Assert.Equal(("refused", "code_wrong"), Result(await hotel.Ask("run", "r1", second.ToUpperInvariant() + "0")));

        clock.Advance(TimeSpan.FromMinutes(5) + TimeSpan.FromSeconds(1));
        Assert.Equal(("refused", "code_old"), Result(await hotel.Ask("run", "r1", second)));
        Assert.Equal(before, hotel.LeftOf("echo"));
        Assert.Equal(("planned", ""), Result(await hotel.Ask("status", "r1")));
    }

    [Theory]
    [InlineData("plan", "3")]
    [InlineData("plan", "0", "r1")]
    [InlineData("plan", "-3", "r1")]
    [InlineData("plan", "3x", "r1")]
    [InlineData("plan", "3", "r_1")]
    [InlineData("plan", "3", "r1", "x")]
    [InlineData("run", "r1")]
    [InlineData("run", "r1", "a b")]
    [InlineData("run", "r;1", "abc")]
    [InlineData("cancel")]
    [InlineData("cancel", "r'1")]
    [InlineData("status", "r1", "0")]
    [InlineData("status", "")]
    public async Task WordsThatDoNotFitAnswerWithTheUsage(params string[] words)
    {
        await using var hotel = await new MarketplaceHotel().Started();

        Assert.Equal([PluginConsole.Usage], await hotel.Run(["purge", "echo", .. words]));
    }

    [Fact]
    public async Task AHotelWithoutADatabaseSaysSo()
    {
        await using var hotel = await new MarketplaceHotel().Install("echo", "off").Started();

        foreach (var words in new string[][] { ["estimate"], ["plan", "1", "r1"], ["run", "r1", "abc"], ["cancel", "r1"], ["status", "r1"] }) {
            Assert.Equal(("refused", "purge_unavailable"), Result(await hotel.Ask(["purge", "echo", .. words])));
        }
    }
}
