using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.Wired;
using Plus.HabboHotel.Items.Wired.Configuration;
using Xunit;

namespace Plus.Tests;

public partial class WiredRuntimeEngineTests
{
    [Fact]
    public void RegisteringStationaryBoxesLeavesExistingPositionsAlone()
    {
        var f = new Fixture();
        var first = f.Add(new ObservedBox());
        first.Reads = 0;

        for (var i = 0; i < 128; i++) {
            f.Action(x: i);
        }

        Assert.Equal(0, first.Reads);
        Assert.False(f.Engine.NeedsFastCycle);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MovementResetsBothTilesBeforeTheNextCycle(bool synchronized)
    {
        var f = new Fixture();
        var left = f.Add(new Timer(), 1);
        var right = f.Add(new Timer(), 2);
        var action = f.Action(x: 1);

        if (synchronized) {
            action.Item.EnableNavigationSynchronization();
        }

        action.Item.GetX = 2;
        var extra = f.Action(x: 3);
        Assert.Equal(2, left.Resets);
        Assert.Equal(2, right.Resets);

        action.Item.SetState(1, 0, 3);
        Assert.True(f.Engine.Remove(extra.Item.Id));
        Assert.Equal(3, left.Resets);
        Assert.Equal(3, right.Resets);

        f.Action(x: 4);
        Assert.Equal(3, left.Resets);
        Assert.Equal(3, right.Resets);
    }

    [Fact]
    public void TimerIndexTracksDuplicateDetachedUnsupportedAndReusedBoxes()
    {
        var f = new Fixture();
        var timer = f.Add(new Timer { Idle = true });
        Assert.False(f.Engine.Add(timer));
        Assert.True(f.Engine.NeedsFastCycle);
        f.Engine.OnFastCycle();
        Assert.Equal(1, timer.Polls);

        f.Furniture.Remove(timer.Item);
        f.Engine.OnCycle();
        Assert.False(f.Engine.NeedsFastCycle);
        Assert.False(f.Engine.Remove(timer.Item.Id));
        Assert.Equal(1, timer.Polls);

        var unsupported = f.Add(new Timer { Descriptor = timer.Descriptor with { Support = WiredBoxSupport.DescriptorOnly } });
        Assert.False(f.Engine.NeedsFastCycle);
        f.Furniture.Add(timer.Item);
        Assert.True(f.Engine.Add(timer));
        f.Engine.OnFastCycle();
        Assert.Equal(2, timer.Polls);
        Assert.Equal(0, unsupported.Polls);

        unsupported.Descriptor = timer.Descriptor;
        f.Engine.OnFastCycle();
        Assert.Equal(1, unsupported.Polls);

        f.Engine.Clear();
        Assert.False(f.Engine.NeedsFastCycle);
        Assert.True(f.Engine.Add(timer));
        Assert.True(f.Engine.Remove(timer.Item.Id));
        Assert.False(f.Engine.NeedsFastCycle);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RebindingATimerCannotRemoveAnotherRegistration(bool clear)
    {
        var f = new Fixture();
        var timer = f.Add(new Timer { Idle = true });
        var original = timer.Item;
        var other = f.Add(new Timer { Idle = true });
        timer.Item = other.Item;

        if (clear) {
            f.Engine.Clear();
            Assert.False(f.Engine.NeedsFastCycle);
        }
        else {
            f.Engine.OnCycle();
            Assert.False(f.Engine.TryGet(original.Id, out _));
            Assert.True(f.Engine.TryGet(other.Item.Id, out _));
            Assert.Equal(1, other.Polls);
        }

        Assert.Null(original.WiredPositions);
        timer.Item = original;
        Assert.True(f.Engine.Add(timer));
        f.Engine.OnFastCycle();
        Assert.Equal(1, timer.Polls);
    }

    private sealed class ObservedBox() : Box(WiredBoxCategory.Action), IWiredItem
    {
        public int Reads;

        Item IWiredItem.Item
        {
            get
            {
                Reads++;

                return Item;
            }
            set => Item = value;
        }
    }
}
