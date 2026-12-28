using MySqlConnector;
using Plus.Plugin.Protocol;
using Plus.Plugins;
using Xunit;

namespace Plus.Tests.Plugins;

/// <summary>What a plugin makes in a table of the hotel is written down with the plugin and the installation that made it.</summary>
public sealed class PluginRecordTests
{
    private static FurniRowSpec Lamp(string plugin) => new(plugin + "_lamp", plugin + "_lamp", "Lamp", 0, 1, 1, false, false, false);

    [FoundationSchemaDatabaseFact]
    public void AFurnitureRowIsRecordedWithTheInstallationThatAddedIt()
    {
        using var hotel = new PluginTestDatabase("furniture", "plugin_records");
        var rows = new PluginFurnitureRows(hotel.Database);

        rows.Add(new("fish", 7), Lamp("fish"));
        rows.Add(new("fishing", 0), Lamp("fishing"));

        Assert.Equal([("furniture", "fish_lamp", "fish", 7L), ("furniture", "fishing_lamp", "fishing", 0L)],
            hotel.List<(string, string, string, long)>("SELECT record.kind, record.name, record.plugin_id, record.install FROM plugin_records record "
                + "JOIN furniture row ON row.id = record.target_id AND row.item_name = record.name ORDER BY record.target_id"));
        Assert.Equal(2, hotel.Read<int>("SELECT COUNT(*) FROM plugin_records WHERE made_at > '2026-01-01'"));
    }

    [FoundationSchemaDatabaseFact]
    public void ARowThatIsThereAlreadyGetsNoRecordAndKeepsTheOneItHas()
    {
        using var hotel = new PluginTestDatabase("furniture", "plugin_records");
        hotel.Run("INSERT INTO furniture (item_name, public_name, sprite_id) VALUES ('fish_hotel', 'Of the hotel', 5)");
        var rows = new PluginFurnitureRows(hotel.Database);
        rows.Add(new("fish", 7), Lamp("fish"));

        Assert.Null(rows.Add(new("fish", 7), Lamp("fish") with { ItemName = "fish_hotel" }));
        Assert.Null(rows.Add(new("fish", 8), Lamp("fish")));

        Assert.Equal(("fish_lamp", 7L), hotel.Read<(string, long)>("SELECT name, install FROM plugin_records"));
    }

    [FoundationSchemaDatabaseFact]
    public void ARowThatCannotBeRecordedIsNotAdded()
    {
        using var hotel = new PluginTestDatabase("furniture");

        Assert.Throws<MySqlException>(() => new PluginFurnitureRows(hotel.Database).Add(new("fish", 7), Lamp("fish")));

        Assert.Equal(0, hotel.Read<int>("SELECT COUNT(*) FROM furniture"));
    }

    [Theory]
    [InlineData(4)]
    [InlineData(9)]
    public async Task TheRowsOfAMarketplacePluginHaveTheNumberOfItsInstallation(int install)
    {
        await using var hotel = await new MarketplaceHotel(PluginHarness.RealLauncher()).Install("furnisher", install: install).Started();
        await hotel.Harness.WaitFor("furnisher", PluginState.Active);

        Assert.All(["furnisher_lamp", "furnisher_ball"], name => Assert.Equal(("furnisher", (long)install), (hotel.Harness.Hotel.FurniRows[name].Plugin, hotel.Harness.Hotel.FurniRows[name].Install)));
    }

    [Fact]
    public async Task TheFurnitureOfWiredBoxesHasTheNumberToo()
    {
        await using var hotel = await new MarketplaceHotel(PluginHarness.RealLauncher()).Install("collision", install: 3).Started();
        await hotel.Harness.WaitFor("collision", PluginState.Active);

        Assert.Equal(3, hotel.Harness.Hotel.FurniRows["collision_avatars_meet"].Install);
    }

    [Fact]
    public async Task TheRowsOfAnUploadedPluginHaveNoInstallation()
    {
        await using var harness = await new PluginHarness().Add("furnisher").Started();
        await harness.WaitFor("furnisher", PluginState.Active);

        Assert.Equal(0, harness.Hotel.FurniRows["furnisher_lamp"].Install);
    }
}
