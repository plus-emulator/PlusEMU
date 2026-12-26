using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Plus.HabboHotel.Camera;
using Plus.HabboHotel.Groups;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.DataFormat;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Users.Inventory.Furniture;
using Xunit;

namespace Plus.Tests;

/// <summary>A photo shows a furni with the same data as the clients in the room.</summary>
public sealed class CameraSceneFurniTests
{
    [Theory]
    [InlineData(InteractionType.GuildItem)]
    [InlineData(InteractionType.GuildGate)]
    [InlineData(InteractionType.GuildForum)]
    public void GroupFurniKeepTheirBadgeAndColours(InteractionType type)
    {
        var scene = Scene(Guild(type));

        var data = Assert.Single(scene.GetProperty("items").EnumerateArray()).GetProperty("data");
        Assert.Equal(2, data.GetProperty("structure").GetInt32());
        Assert.Equal(["1", "4", "b28060s27124", "colour:3:True", "colour:5:False"], Texts(data.GetProperty("values")));
    }

    [Fact]
    public void ARoomWithGroupFurniCarriesTheBadgeParts()
    {
        var parts = Scene(Guild(InteractionType.GuildForum)).GetProperty("badgeParts");

        Assert.Equal("""[{"editorId":65,"codeId":21,"assetOne":"base-a","assetTwo":"base-b"}]""", parts.GetProperty("bases").GetRawText());
        Assert.Equal("""[{"editorId":122,"codeId":104,"assetOne":"symbol-a","assetTwo":""}]""", parts.GetProperty("symbols").GetRawText());
        Assert.Equal("""[{"id":3,"colour":"AA0000"}]""", parts.GetProperty("colours").GetRawText());
    }

    [Fact]
    public void ARoomWithoutGroupFurniCarriesNoBadgeParts() =>
        Assert.False(Scene(Floor(new LegacyDataFormat { Data = "2" })).TryGetProperty("badgeParts", out _));

    [Fact]
    public void ABadgeDisplayKeepsItsBadge()
    {
        var item = Assert.Single(Scene(Floor(new StringArrayDataFormat { Data = ["0", "ADM", "Alice", "1-1-2026"] })).GetProperty("items").EnumerateArray());

        Assert.Equal(["0", "ADM", "Alice", "1-1-2026"], Texts(item.GetProperty("data").GetProperty("values")));
    }

    [Fact]
    public void EveryOtherKindOfDataKeepsItsFields()
    {
        var items = Scene(
            Floor(new MapDataFormat(new() { ["state"] = "1", ["color"] = "blue" })),
            Floor(new VoteResultDataFormat { State = "1", Result = 7 }),
            Floor(new IntArrayDataFormat { Data = [2, 9] }),
            Floor(new HighscoreDataFormat { State = "1", ScoreType = 2, ClearType = 3 }),
            Floor(new CrackableDataFormat { State = "4", Hits = 4, Target = 8 })).GetProperty("items").EnumerateArray().Select(item => item.GetProperty("data").GetRawText()).ToArray();

        Assert.Equal([
            """{"values":[{"key":"state","value":"1"},{"key":"color","value":"blue"}],"structure":1}""",
            """{"state":"1","result":7,"structure":3}""",
            """{"values":[2,9],"structure":5}""",
            """{"state":"1","scoreType":2,"clearType":3,"entries":[],"structure":6}""",
            """{"state":"4","hits":4,"target":8,"structure":7}"""
        ], items);
    }

    [Fact]
    public void PlainFurniStaySmall()
    {
        var item = Assert.Single(Scene(Floor(new LegacyDataFormat { Data = "2" })).GetProperty("items").EnumerateArray());

        Assert.Equal("2", item.GetProperty("extraData").GetString());
        Assert.False(item.TryGetProperty("data", out _));
        Assert.False(item.TryGetProperty("extra", out _));
    }

    [Theory]
    [InlineData(InteractionType.Gift, "7\u0005Look at https://hotel.example\u00057\u000550\u00053\u00054\u00055\u0005Alice\u0005hd-180-1")]
    [InlineData(InteractionType.Trophy, "Alice\t26-12-2026\tVisit https://hotel.example")]
    [InlineData(InteractionType.MusicDisc, "Alice\n26\n12\n2026\n90\nhttps://hotel.example\n512")]
    public void AFurniWhoseTextIsNotDrawnStaysWithoutThatText(InteractionType type, string stored)
    {
        var item = Floor(new LegacyDataFormat());
        item.Definition.InteractionType = type;
        item.ExtraData = FurniExtraData.Load(item.Definition, stored, keepLegacy: true);

        var shown = Assert.Single(Scene(item).GetProperty("items").EnumerateArray());

        Assert.DoesNotContain("hotel.example", shown.GetRawText());
        Assert.DoesNotContain("Alice", shown.GetRawText());
        Assert.Equal(type switch { InteractionType.Gift => GiftWrap.Style(stored), InteractionType.MusicDisc => 512, _ => 0 }, shown.TryGetProperty("extra", out var extra) ? extra.GetInt32() : 0);
    }

    [Fact]
    public void AStickyNoteShowsItsColourWithoutItsText()
    {
        var note = Floor(new LegacyDataFormat { Data = "FFFF33 Look at https://hotel.example" });
        note.Definition.InteractionType = InteractionType.Postit;
        note.Definition.Type = ItemType.Wall;
        note.WallCoordinates = ":w=3,3 l=1,1 l";

        var shown = Assert.Single(Scene(note).GetProperty("items").EnumerateArray());

        Assert.Equal("FFFF33", shown.GetProperty("extraData").GetString());
    }

    [Fact]
    public void AWebAddressInOneFieldLeavesOnlyThatFieldOut()
    {
        var item = Floor(new MapDataFormat(new() { ["state"] = "1", ["name"] = "https://hotel.example" }));

        var shown = Assert.Single(Scene(item).GetProperty("items").EnumerateArray());

        Assert.Equal("""[{"key":"state","value":"1"}]""", shown.GetProperty("data").GetProperty("values").GetRawText());
        Assert.DoesNotContain("hotel.example", shown.GetRawText());
    }

    [Fact]
    public void ARollerIsShownAsInTheRoom()
    {
        var roller = Floor(new LegacyDataFormat { Data = "0" });
        roller.Definition.InteractionType = InteractionType.Roller;

        var item = Assert.Single(Scene(roller).GetProperty("items").EnumerateArray());

        Assert.Equal(1, item.GetProperty("state").GetInt32());
        Assert.Equal("1", item.GetProperty("extraData").GetString());
        Assert.Equal(1, item.GetProperty("extra").GetInt32());
    }

    private static string[] Texts(JsonElement values) => values.EnumerateArray().Select(value => value.GetString()!).ToArray();

    private static JsonElement Scene(params Item[] items) => JsonSerializer.SerializeToElement(
        CameraSnapshotBuilder.Compose(new(4, "0", 0, 0, 0, 2, -1, 0, 0, false, "", "", ""), items, [], groups: Groups()), new JsonSerializerOptions(JsonSerializerDefaults.Web));

    private static Item Floor(FurniObjectData data) => new()
    {
        Id = 17,
        ExtraData = data,
        Definition = new ItemDefinition { SpriteId = 31, Type = ItemType.Floor, InteractionType = InteractionType.None, AdjustableHeights = [], VendingIds = [] }
    };

    private static Item Guild(InteractionType type)
    {
        var data = (RoomData)RuntimeHelpers.GetUninitializedObject(typeof(RoomData));
        data.Id = 2;
        var room = new Room(data, Array.Empty<IRoomComponent>(), TestLogging.Navigation, TestLogging.Logger, TestRoomAchievements.Unused, TestRoomOwners.Unused, Groups());
        typeof(Room).GetField("_interactionClock", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(room, TimeProvider.System);
        var item = Floor(new LegacyDataFormat { Data = "1" });
        item.Definition.InteractionType = type;
        item.GroupId = 4;
        item.RoomId = 2;
        item.Attach(room, TestItemRuntime.Interactors, TestItemRuntime.Travel, TestItemRuntime.Rewards);

        return item;
    }

    private static IGroupManager Groups()
    {
        var group = new Group(4, "Plus", "", "b28060s27124", 2, 1, null, 0, 3, 5, 0, true, GroupMembershipSnapshot.Empty);

        return CatalogSnapshotTestSupport.Proxy<IGroupManager>((method, args) =>
        {
            switch (method) {
                case nameof(IGroupManager.TryGetGroup):
                    args[1] = (int)args[0]! == 4 ? group : null;

                    return args[1] != null;
                case nameof(IGroupManager.GetColourCode):
                    return $"colour:{args[0]}:{args[1]}";
                case "get_" + nameof(IGroupManager.BadgeBases):
                    return new List<GroupBadgeParts> { new(21, "base-a", "base-b", 65) };
                case "get_" + nameof(IGroupManager.BadgeSymbols):
                    return new List<GroupBadgeParts> { new(104, "symbol-a", "", 122) };
                case "get_" + nameof(IGroupManager.BadgeBaseColours):
                    return new List<GroupColours> { new(3, "AA0000") };
                default:
                    throw new InvalidOperationException(method);
            }
        });
    }
}
