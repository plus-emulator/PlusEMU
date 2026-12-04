using Plus.Plugin.Protocol;
using Plus.Plugins;
using Xunit;

namespace Plus.Tests.Plugins;

/// <summary>A plugin in a real plugin process declares tables and reads and writes rows through the emulator.</summary>
[Collection(nameof(PluginProcessTests))]
public sealed class PluginStorageCallTests
{
    private static Task<PluginHarness> Keeper() => new PluginHarness().Add("keeper").Started();

    private static string Keep(PluginHarness harness, params string[] words) => harness.RunAndRead("keeper", "keep", words);

    [Fact]
    public async Task TheTablesOfAPluginAreDeclaredFromItsClasses()
    {
        await using var harness = await Keeper();

        var declared = harness.Hotel.Store.Declared("keeper").ToDictionary(table => table.Name);

        Assert.Equal(["notes", "stats", "visits"], declared.Keys.Order());
        Assert.False(declared["notes"].PlayerData);
        Assert.Equal(
        [
            new Column("Id", ColumnType.Int, 0, 1, false),
            new Column("Text", ColumnType.Text, 40, 0, false),
            new Column("Score", ColumnType.Long, 0, 0, true),
            new Column("Pinned", ColumnType.Bool, 0, 0, false),
            new Column("Weight", ColumnType.Double, 0, 0, false),
            new Column("At", ColumnType.Time, 0, 0, false),
            new Column("Mood", ColumnType.Int, 0, 0, false),
            new Column("Author", ColumnType.Int, 0, 0, false),
        ], declared["notes"].Columns);
        Assert.Equal([new Column("Player", ColumnType.Int, 0, 1, false), new Column("Room", ColumnType.Int, 0, 2, false), new Column("Times", ColumnType.Long, 0, 0, false)],
            declared["visits"].Columns);
        Assert.True(declared["stats"].PlayerData);
        Assert.Equal([new Column("PlayerId", ColumnType.Int, 0, 1, false), new Column("Chats", ColumnType.Long, 0, 0, false), new Column("LastText", ColumnType.Text, 255, 0, false)],
            declared["stats"].Columns);
    }

    [Fact]
    public async Task ARowIsStoredAndReadBackWithEveryKindOfValue()
    {
        await using var harness = await Keeper();

        Assert.Equal("ok", Keep(harness, "put", "4", "70", "hello"));

        Assert.Equal("4|hello|70|True|4.5|2030-01-05T12:00:00Utc|Happy|42", Keep(harness, "get", "4"));
        Assert.Equal("none", Keep(harness, "get", "5"));
    }

    [Fact]
    public async Task RowsAreFoundByKeysRangesValuesAndTheHighestValues()
    {
        await using var harness = await Keeper();
        Keep(harness, "put", "1", "10", "a");
        Keep(harness, "put", "2", "30", "b");
        Keep(harness, "put", "3", "20", "c");
        Keep(harness, "put", "4", "40", "d");

        Assert.Equal("1,3", Keep(harness, "many", "1", "3", "9"));
        Assert.Equal("3,2", Keep(harness, "range", "15", "35"));
        Assert.Equal("2,3", Keep(harness, "range", "15", "35", "desc"));
        Assert.Equal("2", Keep(harness, "where", "30"));
        Assert.Equal("4,2", Keep(harness, "top", "2"));
        Assert.Equal("4", Keep(harness, "count"));
        Assert.Equal("True", Keep(harness, "delete", "2"));
        Assert.Equal("False", Keep(harness, "delete", "2"));
        Assert.Equal("3", Keep(harness, "count"));
    }

    [Fact]
    public async Task AnAmountIsAddedInOneStepAlsoToARowThatDoesNotExist()
    {
        await using var harness = await Keeper();

        Assert.Equal("5", Keep(harness, "add", "7", "5"));
        Assert.Equal("3", Keep(harness, "add", "7", "-2"));
        Assert.Equal("1", Keep(harness, "visit", "15"));
        Assert.Equal("2", Keep(harness, "visit", "15"));
        Assert.Equal("1", Keep(harness, "visit", "16"));
        Assert.Equal(2, harness.Hotel.Store.Row("keeper", "visits", 42, 15)![2].Number);
    }

    [Fact]
    public async Task ATransactionKeepsAllItsWritesOrNone()
    {
        await using var harness = await Keeper();

        Assert.Equal("committed", Keep(harness, "both", "1", "2"));
        Assert.Equal("2", Keep(harness, "count"));
        Assert.Equal("rolled back", Keep(harness, "both", "3", "4", "fail"));
        Assert.Equal("2", Keep(harness, "count"));
        Assert.Equal("none", Keep(harness, "get", "3"));
        Assert.Equal(0, harness.Hotel.Store.OpenTransactions);
    }

    [Fact]
    public async Task AStorageErrorReachesThePluginWithItsTextAndThePluginGoesOn()
    {
        await using var harness = await Keeper();

        Assert.Equal("error Invalid: The column `Weight` of the table `notes` has no index.", Keep(harness, "weights"));
        Assert.Equal("0", Keep(harness, "count"));
        Assert.Equal(PluginState.Active, harness.Status("keeper").State);
    }

    [Fact]
    public async Task APluginWithTablesDoesNotStartInAHotelWithoutPluginStorage()
    {
        await using var harness = new PluginHarness().Add("keeper").Add("echo");
        harness.Hotel.HasStorage = false;

        await harness.Started();

        var keeper = harness.Status("keeper");
        Assert.Equal(PluginState.Failed, keeper.State);
        Assert.Contains("storage", keeper.Detail);
        Assert.Equal(PluginState.Active, harness.Status("echo").State);
    }

    [Fact]
    public async Task ACallThatIsLargerThanTheEmulatorReadsIsRefusedInThePluginProcess()
    {
        await using var harness = await Keeper();

        // The emulator ends a plugin process that sends a message of this size. So the call must not leave the process.
        var answer = Keep(harness, ["many", .. Enumerable.Range(1, 30_000).Select(id => id.ToString())]);

        Assert.StartsWith("error Invalid: The call is larger than 256 KB", answer);
        Assert.Equal((PluginState.Active, 0), (harness.Status("keeper").State, harness.Status("keeper").Restarts));
    }
}
