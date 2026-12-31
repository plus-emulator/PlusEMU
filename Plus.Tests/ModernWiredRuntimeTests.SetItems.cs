using System.Collections.Concurrent;
using System.Reflection;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.Wired;
using Plus.HabboHotel.Items.Wired.Modern.Actions;
using Plus.HabboHotel.Items.Wired.Modern.Triggers;
using Xunit;

namespace Plus.Tests;

public partial class ModernWiredRuntimeTests
{
    [Fact]
    public void LegacyItemSelectionsAreCreatedOnFirstUseAndBelongToOneBox()
    {
        var (room, _, _) = World();
        const string name = "wf_trg_says_something";
        IWiredItem first = new WiredModernTrigger(room, MakeItem(1, name), Descriptor(name));
        IWiredItem second = new WiredModernTrigger(room, MakeItem(2, name), Descriptor(name));
        var storage = Assert.Single(typeof(WiredModernBox).GetFields(BindingFlags.Instance | BindingFlags.NonPublic),
            field => field.FieldType == typeof(ConcurrentDictionary<uint, Item>));
        Assert.Null(storage.GetValue(first));

        var readers = new ConcurrentDictionary<uint, Item>[16];
        Parallel.For(0, readers.Length, i => readers[i] = first.SetItems);
        Assert.All(readers, items => Assert.Same(first.SetItems, items));
        first.SetItems[2] = second.Item;
        Assert.Same(second.Item, first.SetItems[2]);
        Assert.Empty(second.SetItems);

        var replacement = new ConcurrentDictionary<uint, Item>();
        first.SetItems = replacement;
        Assert.Same(replacement, first.SetItems);
        Assert.Same(second.Item, readers[0][2]);
    }
}
