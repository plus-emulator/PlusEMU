using System.Data;
using Microsoft.Extensions.Logging;
using Plus.HabboHotel.Items;
using Xunit;

namespace Plus.Tests;

public class ItemDataManagerLoadTests
{
    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData("1", true)]
    [InlineData("0", false)]
    [InlineData("True", true)]
    [InlineData("False", false)]
    [InlineData(1, true)]
    [InlineData(0, false)]
    [InlineData(null, false)]
    public void FurnitureBooleanCellsSupportNativeAndLegacyValues(object? value, bool expected) =>
        Assert.Equal(expected, FurnitureNumbers.BooleanFromCell(value));

    [Fact]
    public void NativeAndNullableBooleanCellsLoadWithoutDroppingFurniture()
    {
        var manager = new ItemDataManager(new RecordingLogger(), null!);
        var table = CreateFurnitureTable(typeof(object));
        table.Rows.Add("3", "15", "native_bool", "Native bool", "s", "1", "1", "1", true, false, DBNull.Value, true, true, false, true, true,
            "default", "0", "0", "1", "", "0", "0", false, true);

        manager.Load(table);

        var definition = Assert.Single(manager.Items).Value;
        Assert.True(definition.Stackable);
        Assert.False(definition.Walkable);
        Assert.False(definition.IsSeat);
        Assert.True(definition.AllowEcotronRecycle);
        Assert.False(definition.AllowMarketplaceSell);
        Assert.False(definition.IsRare);
        Assert.True(definition.ExtraRot);
    }

    [Fact]
    public void ADeletedRowIsForgottenAlsoWhenAReloadReadItBefore()
    {
        var manager = new ItemDataManager(new RecordingLogger(), null!);
        var hotel = CreateFurnitureTable(typeof(object));
        hotel.Rows.Add("3", "15", "chair", "Chair", "s", "1", "1", "1", true, false, DBNull.Value, true, true, false, true, true,
            "default", "0", "0", "1", "", "0", "0", false, false);
        hotel.Rows.Add("4", "16", "tfrow_lamp", "Lamp", "s", "1", "1", "1", true, false, DBNull.Value, true, true, false, true, true,
            "tfrow_lamp", "0", "0", "2", "", "0", "0", false, false);
        hotel.Rows.Add("5", "16", "lamp", "Lamp", "s", "1", "1", "1", true, false, DBNull.Value, true, true, false, true, true,
            "default", "0", "0", "2", "", "0", "0", false, false);
        manager.Load(hotel);
        var before = manager.Items;
        Assert.Equal(4u, manager.Gifts[16]);

        var mark = manager.Changes;
        manager.Remove([4]);

        Assert.Equal([3u, 5u], manager.Items.Keys.Order());
        Assert.Equal(5u, manager.Gifts[16]);
        Assert.Equal(3, before.Count);

        manager.Load(hotel, mark);

        Assert.Equal([3u, 5u], manager.Items.Keys.Order());
        Assert.Equal((3u, 5u), (manager.Gifts[15], manager.Gifts[16]));
    }

    [Fact]
    public void ARowThatWasAddedAndDeletedWhileAReloadReadsTheTableStaysAway()
    {
        var manager = new ItemDataManager(new RecordingLogger(), null!);
        var hotel = CreateFurnitureTable(typeof(object));
        var plugin = CreateFurnitureTable(typeof(object));
        plugin.Rows.Add("4", "16", "tfrow_lamp", "Lamp", "s", "1", "1", "1", true, false, DBNull.Value, true, true, false, true, true,
            "tfrow_lamp", "0", "0", "2", "", "0", "0", false, false);

        var mark = manager.Changes;
        manager.Add(plugin);
        manager.Remove([4]);
        manager.Load(hotel, mark);

        Assert.Empty(manager.Items);
        Assert.Empty(manager.Gifts);
    }

    [Fact]
    public void ARowThatAPluginAddsWhileAReloadReadsTheTableIsKept()
    {
        var manager = new ItemDataManager(new RecordingLogger(), null!);
        var hotel = CreateFurnitureTable(typeof(object));
        hotel.Rows.Add("3", "15", "chair", "Chair", "s", "1", "1", "1", true, false, DBNull.Value, true, true, false, true, true,
            "default", "0", "0", "1", "", "0", "0", false, false);
        manager.Load(hotel);
        var plugin = CreateFurnitureTable(typeof(object));
        plugin.Rows.Add("4", "16", "tfrow_lamp", "Lamp", "s", "1", "1", "1", true, false, DBNull.Value, true, true, false, true, true,
            "tfrow_lamp", "0", "0", "2", "", "0", "0", false, false);

        var mark = manager.Changes;
        manager.Add(plugin);
        manager.Load(hotel, mark);

        Assert.Equal([3u, 4u], manager.Items.Keys.Order());
        Assert.Equal(4u, manager.Gifts[16]);
    }

    [Fact]
    public void ADefinitionTakesItsAssetDirectionsByClassname()
    {
        var manager = new ItemDataManager(new RecordingLogger(), null!);
        var table = CreateFurnitureTable(typeof(object));
        table.Rows.Add("3", "15", "wf_antenna2", "Antenna", "s", "1", "1", "1", true, false, DBNull.Value, true, true, false, true, true,
            "default", "0", "0", "1", "", "0", "0", false, false);

        manager.Load(table);

        Assert.Equal(new[] { 0, 2 }, Assert.Single(manager.Items).Value.Directions);
    }

    [Fact]
    public void ADefinitionTakesTheDefaultDirectionOfItsClassnamesFurnidataRow()
    {
        var manager = new ItemDataManager(new RecordingLogger(), null!);
        var table = CreateFurnitureTable(typeof(object));
        table.Columns.Add("default_dir", typeof(object));
        table.Columns.Add("has_furnidata", typeof(object));
        table.Rows.Add("3", "15", "wf_antenna2", "Antenna", "s", "1", "1", "1", true, false, DBNull.Value, true, true, false, true, true,
            "default", "0", "0", "1", "", "0", "0", false, false, 2, true);
        table.Rows.Add("4", "16", "wf_antenna2", "Antenna", "s", "1", "1", "1", true, false, DBNull.Value, true, true, false, true, true,
            "default", "0", "0", "1", "", "0", "0", false, false, 0, false);
        table.Rows.Add("5", "17", "wf_colortile", "Tile", "s", "1", "1", "1", true, false, DBNull.Value, true, true, false, true, true,
            "default", "0", "0", "1", "", "0", "0", false, false, DBNull.Value, true);

        manager.Load(table);

        Assert.Equal(2, manager.Items[3].DefaultDirection);
        Assert.Equal(2, manager.Items[4].DefaultDirection);
        Assert.Equal(0, manager.Items[5].DefaultDirection);
    }

    [Theory]
    [InlineData("pet_breeding_dog", "0,10,29", 0)]
    [InlineData("pet_breeding_terrier", "3,10,25", 3)]
    [InlineData("pet_breeding_pig", "5,10,30", 5)]
    [InlineData("nest_plow_red", "", null)]
    [InlineData("clothing_nftsoda", "3442, 3443", null)]
    public void ABreedingBoxIsForThePetTypeInItsCustomParams(string itemName, string customParams, int? petType)
    {
        var manager = new ItemDataManager(new RecordingLogger(), null!);
        var table = CreateFurnitureTable(typeof(object));
        table.Columns.Add("custom_params", typeof(object));
        table.Rows.Add("3", "15", itemName, "Box", "s", "1", "1", "1", true, true, DBNull.Value, true, true, false, true, true,
            "default", "0", "0", "1", "", "0", "0", false, false, customParams);

        manager.Load(table);

        Assert.Equal(petType, Assert.Single(manager.Items).Value.BreedingPetType);
    }

    [Fact]
    public void APetPackageTakesItsPetAndFurniFromCustomParamsAndKeepsItsRevision()
    {
        var manager = new ItemDataManager(new RecordingLogger(), null!);
        var table = CreateFurnitureTable(typeof(object));
        table.Columns.Add("custom_params", typeof(object));
        table.Columns.Add("revision", typeof(object));
        table.Rows.Add("3", "18978", "newbie_cat_package", "Your first Habbo Cat", "s", "1", "1", "1", true, false, DBNull.Value, true, true, false, true, true,
            "default", "0", "0", "1", "", "0", "0", false, false, "1 newbie_nest", 75424);
        table.Rows.Add("4", "3897", "newbie_nest", "Nest", "s", "1", "1", "0.1", true, false, DBNull.Value, true, true, false, true, true,
            "default", "0", "0", "1", "", "0", "0", false, false, DBNull.Value, DBNull.Value);

        manager.Load(table);

        Assert.Equal(new PetPackage(1, "newbie_nest"), manager.Items[3].PetPackage);
        Assert.Equal(75424, manager.Items[3].Revision);
        Assert.Null(manager.Items[4].PetPackage);
        Assert.Equal(0, manager.Items[4].Revision);
    }

    [Fact]
    public void AnEggWithoutCustomParamsHoldsItsHatchling()
    {
        var manager = new ItemDataManager(new RecordingLogger(), null!);
        var table = CreateFurnitureTable(typeof(object));
        table.Columns.Add("custom_params", typeof(object));
        table.Rows.Add("3", "8156", "velociraptor_egg", "Velociraptor Egg", "s", "1", "1", "1", true, false, DBNull.Value, true, true, false, true, true,
            "default", "0", "0", "1", "", "0", "0", false, false, DBNull.Value);

        manager.Load(table);

        Assert.Equal(PetPackage.Hatchling("velociraptor_egg"), manager.Items[3].PetPackage);
        Assert.NotNull(manager.Items[3].PetPackage);
    }

    [Theory]
    [InlineData("1 newbie_nest", 1, "newbie_nest")]
    [InlineData("2 waterbowl*2", 2, "waterbowl*2")]
    [InlineData("11 nest_frog PET05", 11, "nest_frog")]
    [InlineData(" 12  nest_dragon ", 12, "nest_dragon")]
    public void PetPackagesAreReadFromHabboCustomParams(string customParams, int petType, string furniName) =>
        Assert.Equal(new PetPackage(petType, furniName), ItemDataManager.ReadPetPackage(customParams));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("3442, 3443")]
    [InlineData("6608")]
    [InlineData("-1 newbie_nest")]
    [InlineData("cat newbie_nest")]
    public void OtherCustomParamsHoldNoPetPackage(string? customParams) => Assert.Null(ItemDataManager.ReadPetPackage(customParams));

    [Fact]
    public void ABadRowIsLoggedAndSkippedWithoutWaitingForTheConsole()
    {
        var logger = new RecordingLogger();
        var manager = new ItemDataManager(logger, null!);
        var table = CreateFurnitureTable(typeof(string));
        table.Rows.Add("1", "13", "shelves_norja", "Bookcase", "s", "1", "1", "1", "1", "0", "0", "1", "1", "1", "1", "1", "vendingmachine", "0", "0", "1", "1003,1004", "0", "0", "0", "0");
        table.Rows.Add("2", "14", "broken", "Broken", "s", "1", "1", "1", "1", "0", "0", "1", "1", "1", "1", "1", "default", "0", "0", "1", "1,abc", "0", "0", "0", "0");

        manager.Load(table);

        Assert.Equal([1u], manager.Items.Keys);
        Assert.Equal([1003, 1004], manager.Items[1].VendingIds);
        Assert.Equal(1u, manager.Gifts[13]);
        var error = Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Error);
        Assert.Contains("#2", error.Message);
    }

    [Fact]
    public void AnAddedRowJoinsTheLoadedDefinitionsWithTheInteractionOfItsPluginBall()
    {
        var manager = new ItemDataManager(new RecordingLogger(), null!);
        var table = CreateFurnitureTable(typeof(object));
        table.Rows.Add("3", "15", "hotel_chair", "Chair", "s", "1", "1", "1", true, false, false, true, true, true, true, true,
            "default", "0", "0", "1", "", "0", "0", false, false);
        manager.Load(table);
        var loaded = manager.Items;
        var row = CreateFurnitureTable(typeof(object));
        row.Rows.Add("4", "16", "tfadd_ball", "Ball", "s", "1", "1", "0", false, true, false, true, true, true, true, true,
            "tfadd_ball", "0", "0", "1", "", "0", "0", false, false);
        Plus.HabboHotel.Items.Plugins.PluginFurni.Add(new Plus.HabboHotel.Items.Plugins.PluginBall("tfadd_ball", "tfadd", Plus.HabboHotel.Rooms.Games.Football.BallParameters.Default));

        try {
            manager.Add(row);
        }
        finally {
            Plus.HabboHotel.Items.Plugins.PluginFurni.Remove("tfadd_ball");
        }

        Assert.Equal([3u, 4u], manager.Items.Keys.Order());
        Assert.Same(loaded[3], manager.Items[3]);
        Assert.Equal((InteractionType.Football, "tfadd_ball", true), (manager.Items[4].InteractionType, manager.Items[4].InteractionName, manager.Items[4].Walkable));
        Assert.Equal(4u, manager.Gifts[16]);
    }

    [Fact]
    public void StreamedDefinitionsKeepIndependentListsAndOptionalFields()
    {
        var manager = new ItemDataManager(new RecordingLogger(), null!);
        var table = CreateFurnitureTable(typeof(object));
        table.Columns.Add("custom_params", typeof(string));
        table.Columns.Add("name", typeof(string));
        table.Columns.Add("furni_line", typeof(string));

        foreach (var id in new[] { "1", "2", "3" }) {
            table.Rows.Add(id, id, "chair" + id, "Chair", "s", "1", "1", "1", true, false, false, true, true, true, true, true,
                "default", "0", "0", "1", id == "3" ? "2,3" : "", id == "3" ? "1.5,2" : "0", "0", false, false,
                id == "3" ? "4,5" : "", "Name" + id, "chairs");
        }

        manager.Load(table);
        manager.Items[1].VendingIds.Add(17);
        manager.Items[1].AdjustableHeights.Add(2);
        Assert.Empty(manager.Items[2].VendingIds);
        Assert.Empty(manager.Items[2].AdjustableHeights);
        Assert.Equal([2, 3], manager.Items[3].VendingIds);
        Assert.Equal([1.5, 2], manager.Items[3].AdjustableHeights);
        Assert.Equal([4, 5], manager.Items[3].FigureSetIds);
        Assert.Equal("Name3", manager.Items[3].FurniName);
        Assert.Equal("chairs", manager.Items[3].FurniLine);
    }

    private static DataTable CreateFurnitureTable(Type booleanColumnType)
    {
        var table = new DataTable();
        var booleanColumns = new HashSet<string>
        {
            "can_stack", "is_walkable", "can_sit", "allow_recycle", "allow_trade", "allow_marketplace_sell", "allow_gift", "allow_inventory_stack", "is_rare", "extra_rot"
        };

        foreach (var column in new[] { "id", "sprite_id", "item_name", "public_name", "type", "width", "length", "stack_height", "can_stack", "is_walkable",
                     "can_sit", "allow_recycle", "allow_trade", "allow_marketplace_sell", "allow_gift", "allow_inventory_stack", "interaction_type", "wired_id",
                     "behaviour_data", "interaction_modes_count", "vending_ids", "height_adjustable", "effect_id", "is_rare", "extra_rot" }) {
            table.Columns.Add(column, booleanColumns.Contains(column) ? booleanColumnType : typeof(string));
        }

        return table;
    }

    private sealed class RecordingLogger : ILogger<ItemDataManager>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = new();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception)));
    }
}
