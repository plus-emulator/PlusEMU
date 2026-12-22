using Plus.HabboHotel.Items;
using Plus.HabboHotel.Users.Inventory.Furniture;
using Xunit;

namespace Plus.Tests;

// A gift goes to the client as Habbo's present map. Its stored text keeps the old fields first, so older gifts still open.
public sealed class GiftDataTests
{
    private const string Figure = "hd-180-1.ch-210-66";

    private static readonly ItemDefinition Present = new() { Id = 60, ItemName = "present_gen", Type = ItemType.Floor, InteractionType = InteractionType.Gift };

    private static string Stored(string message = "Merry Christmas") =>
        $"recipient\u0005{message}\u00057\u000550\u00053\u00054\u00055\u0005Gemma\u0005{Figure}\u0005chair";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AGiftGoesToTheClientAsHabbosPresentMap(bool keepLegacy)
    {
        var data = FurnitureDataSnapshot.Capture(FurniExtraData.Load(Present, Stored(), keepLegacy));

        Assert.Equal(
        [
            new("MESSAGE", "Merry Christmas"), new("EXTRA_PARAM", ""), new("PURCHASER_FIGURE", Figure), new("state", "0"),
            new("PURCHASER_NAME", "Gemma")
        ], [.. Assert.IsType<FurnitureDataSnapshot.Map>(data).Values]);
    }

    [Fact]
    public void AGiftWithAnEmptyMessageStillSendsTheMessageKey()
    {
        var data = FurnitureDataSnapshot.Capture(FurniExtraData.Load(Present, Stored(""), keepLegacy: true));

        Assert.Contains(new KeyValuePair<string, string>("MESSAGE", ""), Assert.IsType<FurnitureDataSnapshot.Map>(data).Values);
    }

    [Fact]
    public void AGiftWithoutSenderDetailsLeavesThemOutOfTheMap()
    {
        var data = FurnitureDataSnapshot.Capture(FurniExtraData.Load(Present, "recipient\u0005Hi\u00057\u000550\u00053\u00054\u00055", keepLegacy: true));

        Assert.Equal([new("MESSAGE", "Hi"), new("EXTRA_PARAM", ""), new("state", "0")], [.. Assert.IsType<FurnitureDataSnapshot.Map>(data).Values]);
    }

    [Fact]
    public void AGiftFromStaffNamesItsSenderTrusted()
    {
        var data = FurnitureDataSnapshot.Capture(FurniExtraData.Load(Present, Stored() + "\u00051", keepLegacy: true));

        Assert.Contains(new KeyValuePair<string, string>("TRUSTED_SENDER", "true"), Assert.IsType<FurnitureDataSnapshot.Map>(data).Values);
    }

    [Theory]
    [InlineData("")]
    [InlineData("\u0005")]
    [InlineData("\u00050")]
    public void AGiftFromAnyoneElseDoesNotNameItsSenderTrusted(string ending)
    {
        var data = FurnitureDataSnapshot.Capture(FurniExtraData.Load(Present, Stored() + ending, keepLegacy: true));

        Assert.DoesNotContain(Assert.IsType<FurnitureDataSnapshot.Map>(data).Values, pair => pair.Key == "TRUSTED_SENDER");
    }

    [Theory]
    [InlineData("\u0005\u00051", false)]
    [InlineData("\u00051\u00051", true)]
    public void AGiftWithAHiddenSenderLeavesTheNameAndTheFigureOutOfTheMap(string ending, bool isTrusted)
    {
        var item = new InventoryItem { Id = 1, Definition = Present, ExtraData = FurniExtraData.Load(Present, Stored() + ending, keepLegacy: false) };

        var map = Assert.IsType<FurnitureDataSnapshot.Map>(InventoryItemSnapshot.Capture(item).Data);

        Assert.Equal(isTrusted ? ["MESSAGE", "EXTRA_PARAM", "state", "TRUSTED_SENDER"] : ["MESSAGE", "EXTRA_PARAM", "state"], map.Values.Select(pair => pair.Key));
        Assert.Contains("Gemma", item.ExtraData.Serialize());
    }

    [Fact]
    public void AGiftInTheInventoryKeepsItsStoredText()
    {
        Assert.Equal(Stored(), FurniExtraData.Load(Present, Stored(), keepLegacy: false).Serialize());
    }

    [Fact]
    public void AGiftInTheInventoryListGoesToTheClientAsTheSameMap()
    {
        var item = new InventoryItem { Id = 1, Definition = Present, ExtraData = FurniExtraData.Load(Present, Stored(), keepLegacy: false) };

        var map = Assert.IsType<FurnitureDataSnapshot.Map>(InventoryItemSnapshot.Capture(item).Data);

        Assert.Equal(["MESSAGE", "EXTRA_PARAM", "PURCHASER_FIGURE", "state", "PURCHASER_NAME"], map.Values.Select(pair => pair.Key));
        Assert.Contains(new KeyValuePair<string, string>("PURCHASER_NAME", "Gemma"), map.Values);
    }

    [Fact]
    public void AGiftWithSenderDetailsKeepsItsBoxAndRibbon()
    {
        Assert.Equal(4005, GiftWrap.Style(Stored()));
    }
}
