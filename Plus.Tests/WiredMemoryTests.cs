using System.Text.Json;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.Wired.Configuration;
using Plus.HabboHotel.Items.Wired.Modern.Triggers;
using Xunit;

namespace Plus.Tests;

public partial class ModernWiredRuntimeTests
{
    [Fact]
    public void TriggerEventsAreReadOnlyAndSpecificToTheirKind()
    {
        var (room, _, _) = World();
        WiredModernTrigger Trigger(uint id, string name) => new(room, MakeItem(id, name), Descriptor(name));
        var first = Trigger(1, "wf_trg_says_something");
        var second = Trigger(2, "wf_trg_says_something");
        var arrival = Trigger(3, "wf_trg_enter_room");

        Assert.Same(first.Events, second.Events);
        Assert.NotEqual(Assert.Single(first.Events), Assert.Single(arrival.Events));
        Assert.False(first.Events is System.Collections.IList { IsReadOnly: false });
    }

    [Fact]
    public void EmptyEditorStateCanBeSharedWithoutChangingSavedSelections()
    {
        var empty = new WiredNativeEditorConfiguration();
        var copy = JsonSerializer.Deserialize<WiredNativeEditorConfiguration>(JsonSerializer.Serialize(empty))!;
        Assert.Same(empty.SavedState, copy.SavedState);

        var dropped = empty with { SavedState = new() { StateDropped = true } };
        var snapshot = empty with { SavedState = new() { Snapshots = [new(1, 2, 3, 4, 5, 6, "1")] } };
        Assert.True(dropped.SavedState.StateDropped);
        Assert.False(empty.SavedState.StateDropped);
        Assert.Equal("1", Assert.Single(snapshot.SavedState.Snapshots).State);
        Assert.Empty(copy.SavedState.Snapshots);
        Assert.True((empty with { SavedState = new() { Snapshots = default } }).SavedState.Snapshots.IsDefault);
        Assert.Null((empty with { SavedState = null! }).SavedState);
    }

    [Fact]
    public void SingleTileItemsDoNotKeepAStaleFootprintWhenResized()
    {
        var item = new Item { Definition = new() { Width = 1, Length = 1 } };
        var anchorOnly = item.GetAffectedTiles;
        Assert.Empty(anchorOnly);
        item.Definition.Width = 2;
        Assert.Single(item.GetAffectedTiles);
        item.SetState(2, 3, 1);
        item.Definition.Width = 1;
        Assert.Same(anchorOnly, item.GetAffectedTiles);
        item.Definition.Length = 3;
        Assert.Equal(2, item.GetAffectedTiles.Count);
    }
}
