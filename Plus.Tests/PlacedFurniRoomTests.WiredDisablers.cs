using System.Collections.Concurrent;
using System.Reflection;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.DataFormat;
using Plus.HabboHotel.Items.Wired;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Users.Inventory.Furniture;
using Xunit;

namespace Plus.Tests;

public partial class PlacedFurniRoomTests
{
    private static Item WiredDisabler(uint id, bool on, int x = 1)
    {
        var item = Furni(id, InteractionType.WiredDisabler, WiredBoxType.None);
        item.RoomId = RoomId;
        item.UserId = 7;
        item.SetState(x, 1, 0);
        item.ExtraData = new LegacyDataFormat { Data = on ? "1" : "0" };

        return item;
    }

    [Fact]
    public void WiredDisablerReflectsLiveStateAndFloorMembership()
    {
        var handler = _room.GetRoomItemHandler();
        Assert.False(ConfigurationItemStates.WiredDisabled(_room));
        var before = handler.FloorRevision;
        var item = WiredDisabler(71, false);
        Assert.True(handler.SetFloorItem(null, item, 1, 1, 0, true, false, false));
        var placed = handler.FloorRevision;
        Assert.True(placed > before);
        Assert.False(ConfigurationItemStates.WiredDisabled(_room));

        item.LegacyDataString = "1";
        Assert.True(ConfigurationItemStates.WiredDisabled(_room));
        item.LegacyDataString = "0";
        Assert.False(ConfigurationItemStates.WiredDisabled(_room));
        item.LegacyDataString = "1";
        Assert.False(handler.AdmitFloorItem(WiredDisabler(item.Id, false)));
        Assert.Equal(placed, handler.FloorRevision);
        Assert.True(ConfigurationItemStates.WiredDisabled(_room));

        Assert.True(handler.RemoveFurniture(_client, item));
        Assert.True(handler.FloorRevision > placed);
        Assert.False(ConfigurationItemStates.WiredDisabled(_room));
        var replacement = WiredDisabler(item.Id, false);
        Assert.True(handler.SetFloorItem(null, replacement, 1, 1, 0, true, false, false));
        Assert.Same(replacement, handler.GetItem(item.Id));
        Assert.False(ConfigurationItemStates.WiredDisabled(_room));
        replacement.LegacyDataString = "1";
        Assert.True(ConfigurationItemStates.WiredDisabled(_room));
    }

    [Fact]
    public void ReloadReplacesTheDisablersEvenWhenTheFloorCountStaysTheSame()
    {
        var handler = _room.GetRoomItemHandler();
        var first = WiredDisabler(72, false);
        var second = WiredDisabler(73, true, 2);
        handler.LoadFurniture([first, second]);
        Assert.True(ConfigurationItemStates.WiredDisabled(_room));
        second.LegacyDataString = "0";
        Assert.False(ConfigurationItemStates.WiredDisabled(_room));
        first.LegacyDataString = "1";
        Assert.True(ConfigurationItemStates.WiredDisabled(_room));

        var loaded = handler.FloorRevision;
        handler.LoadFurniture([WiredDisabler(72, false), WiredDisabler(73, false, 2)]);
        Assert.True(handler.FloorRevision > loaded);
        Assert.False(ConfigurationItemStates.WiredDisabled(_room));
        handler.LoadFurniture([WiredDisabler(74, false), WiredDisabler(75, true, 2)]);
        Assert.True(ConfigurationItemStates.WiredDisabled(_room));
        loaded = handler.FloorRevision;
        handler.LoadFurniture([]);
        Assert.True(handler.FloorRevision > loaded);
        Assert.False(ConfigurationItemStates.WiredDisabled(_room));
    }

    [Fact]
    public void RemovingAllOwnedFurnitureInvalidatesTheDisablerLookup()
    {
        var handler = _room.GetRoomItemHandler();
        var item = WiredDisabler(76, true);
        Inventory(new InventoryItem { Id = 999, Definition = item.Definition });
        handler.LoadFurniture([item]);
        var loaded = handler.FloorRevision;
        Assert.True(ConfigurationItemStates.WiredDisabled(_room));

        Assert.Same(item, Assert.Single(handler.RemoveItems(_client)));
        Assert.True(handler.FloorRevision > loaded);
        Assert.False(ConfigurationItemStates.WiredDisabled(_room));
    }

    [Fact]
    public void TemporaryWiredDisablerStopsApplyingAsSoonAsItLeaves()
    {
        var handler = _room.GetRoomItemHandler();
        var definition = WiredDisabler(77, false).Definition;
        definition.Length = definition.Width = 1;
        definition.Modes = 2;
        Assert.False(ConfigurationItemStates.WiredDisabled(_room));

        var item = handler.PlaceTemporaryFloorItem(definition, 7, 1, 1, 0, state: "1");
        Assert.NotNull(item);
        Assert.True(ConfigurationItemStates.WiredDisabled(_room));
        Assert.True(handler.RemoveTemporaryFloorItem(item));
        Assert.False(ConfigurationItemStates.WiredDisabled(_room));
    }

    [Fact]
    public void PrepopulatedFloorChecksTheCurrentDisablerEvenAfterReplacement()
    {
        var handler = _room.GetRoomItemHandler();
        var floor = (ConcurrentDictionary<uint, Item>)typeof(RoomItemHandling)
            .GetField("_floorItems", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(handler)!;
        Assert.False(ConfigurationItemStates.WiredDisabled(_room));
        floor[78] = WiredDisabler(78, true);
        Assert.True(ConfigurationItemStates.WiredDisabled(_room));
        floor[78] = WiredDisabler(78, false);
        Assert.False(ConfigurationItemStates.WiredDisabled(_room));

        Assert.True(floor.TryRemove(78, out _));
        floor[79] = WiredDisabler(79, true);
        Assert.True(ConfigurationItemStates.WiredDisabled(_room));
        floor.Clear();
        Assert.False(ConfigurationItemStates.WiredDisabled(_room));
    }
}
