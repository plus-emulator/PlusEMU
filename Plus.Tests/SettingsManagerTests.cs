using System.Data;
using Microsoft.Extensions.Logging.Abstractions;
using Plus.Core.Language;
using Plus.Core.Settings;
using Plus.Database;
using Plus.HabboHotel.Rooms.PathFinding;
using Xunit;

namespace Plus.Tests;

public sealed class SettingsManagerTests
{
    [Fact]
    public async Task ReloadKeepsMixedCaseValuesVerbatim()
    {
        const string url = "https://Cdn.Example.COM/Gamedata/Furnidata.xml?Token=AbC123";
        var settings = await Load(("hotel.asset.url", url));

        Assert.Equal(url, settings.TryGetValue("hotel.asset.url"));
        Assert.Equal(url, settings.GetOptionalValue("hotel.asset.url"));
    }

    [Theory]
    [InlineData("v2", "habbo2013", "none", "strict", "nearest")]
    [InlineData("V2", "Habbo2013", "None", "Strict", "Nearest")]
    [InlineData("V2", "HABBO2013", "NONE", "STRICT", "NEAREST")]
    public async Task PathfindingKeywordsStayCaseInsensitive(string engine, string profile, string down, string corner, string unreachable)
    {
        var settings = PathfindingSettings.Load(await Load(("pathfinding.engine", engine), ("pathfinding.profile", profile),
            ("pathfinding.max_step_down", down), ("pathfinding.corner_rule", corner), ("pathfinding.unreachable_policy", unreachable),
            ("pathfinding.layering_enabled", "1"), ("pathfinding.stacktool_legacy_collision", "0")));
        Assert.Equal("habbo2013", settings.Profile);
        Assert.True(settings.UnlimitedDown);
        Assert.Equal(CornerRule.Strict, settings.CornerRule);
        Assert.Equal("nearest", settings.UnreachablePolicy);
        Assert.True(settings.LayeringEnabled);
        Assert.False(settings.StacktoolLegacyCollision);
    }

    [Fact]
    public async Task AReloadThatReadsForgottenKeysReadsAgain()
    {
        var (old, now) = (Table(("plugin.fish.max", "5"), ("hotel.name", "Plus")), Table(("hotel.name", "Plus")));
        SettingsManager? settings = null;
        LanguageManager? texts = null;
        settings = new(new ChangingDatabase(old, now, () => settings!.Forget(["plugin.fish.max"])), NullLogger<SettingsManager>.Instance);
        texts = new(new ChangingDatabase(old, now, () => texts!.Forget(["plugin.fish.max"])), NullLogger<LanguageManager>.Instance);

        await settings.Reload();
        await texts.Reload();

        Assert.Null(settings.GetOptionalValue("plugin.fish.max"));
        Assert.Equal("No language locale found for [plugin.fish.max]", texts.TryGetValue("plugin.fish.max"));
        Assert.Equal(("Plus", "Plus"), (settings.TryGetValue("hotel.name"), texts.TryGetValue("hotel.name")));
    }

    private static DataTable Table(params (string Key, string Value)[] rows)
    {
        var table = new DataTable();
        table.Columns.Add("key", typeof(string));
        table.Columns.Add("value", typeof(string));

        foreach (var (key, value) in rows) {
            table.Rows.Add(key, value);
        }

        return table;
    }

    /// <summary>The first read gets the old rows, and something happens before it ends. Every later read gets the new rows.</summary>
    private sealed class ChangingDatabase(DataTable old, DataTable now, Action during) : IDatabase
    {
        private int _reads;
        public bool IsConnected() => true;
        public IDbConnection Connection() => _reads++ == 0 ? new RoomModelAccessTests.ReaderConnection(old, during) : new RoomModelAccessTests.ReaderConnection(now, null);
    }

    private static async Task<SettingsManager> Load(params (string Key, string Value)[] rows)
    {
        var settings = new SettingsManager(new Database(Table(rows)), NullLogger<SettingsManager>.Instance);
        await settings.Reload();

        return settings;
    }

    private sealed class Database(DataTable table) : IDatabase
    {
        public bool IsConnected() => true;
        public IDbConnection Connection() => new RoomModelAccessTests.ReaderConnection(table, null);
    }
}
