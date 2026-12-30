using Plus.HabboHotel.Items;
using Plus.HabboHotel.Rooms.Instance;
using Xunit;

namespace Plus.Tests;

public sealed class WiredDeferredObjectUpdatesTests
{
    private readonly WiredDeferredObjectUpdates _updates = new();

    [Fact]
    public void NothingHeldGivesNothingToSend()
    {
        Assert.False(_updates.TryTake(out var items, out var turned));
        Assert.Null(items);
        Assert.Null(turned);
    }

    [Fact]
    public void FurniThatChangesTwiceIsHeldOnceInFirstChangeOrder()
    {
        var first = Furni(1);
        var second = Furni(2);

        Assert.False(MoveTile(first));
        Assert.False(MoveTile(second));
        Assert.False(MoveTile(first));

        AssertTaken([first, second], []);
    }

    [Fact]
    public void SecondChangeInPlaceWithoutAnimationIsSentByTheCaller()
    {
        var item = Furni(1);

        Assert.False(ChangeInPlace(item, noAnimation: true));
        Assert.True(ChangeInPlace(item, noAnimation: true));
        Assert.True(ChangeInPlace(item, noAnimation: true));

        Assert.False(_updates.TryTake(out _, out _));
    }

    [Fact]
    public void SecondChangeInPlaceWithAnimationStaysHeld()
    {
        var item = Furni(1);

        Assert.False(ChangeInPlace(item, noAnimation: false));
        Assert.False(ChangeInPlace(item, noAnimation: false));

        AssertTaken([item], []);
    }

    [Fact]
    public void ChangeInPlaceAfterATileChangeStaysHeld()
    {
        var item = Furni(1);

        Assert.False(MoveTile(item));
        Assert.False(ChangeInPlace(item, noAnimation: true));
        Assert.False(ChangeInPlace(item, noAnimation: true, turned: true));

        AssertTaken([item], []);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void OnlyATurnWithoutAnimationIsMarkedAsTurned(bool noAnimation, bool marked)
    {
        var item = Furni(1);

        Assert.False(ChangeInPlace(item, noAnimation, turned: true));

        AssertTaken([item], marked ? [item] : []);
    }

    [Fact]
    public void TileChangeAfterATurnDropsTheTurn()
    {
        var item = Furni(1);

        Assert.False(ChangeInPlace(item, noAnimation: true, turned: true));
        Assert.False(MoveTile(item));

        AssertTaken([item], []);
    }

    [Fact]
    public void FurniSentByTheCallerLeavesOtherFurniHeld()
    {
        var turnedOnce = Furni(1);
        var turnedTwice = Furni(2);

        Assert.False(ChangeInPlace(turnedTwice, noAnimation: true, turned: true));
        Assert.False(ChangeInPlace(turnedOnce, noAnimation: true, turned: true));
        Assert.True(ChangeInPlace(turnedTwice, noAnimation: true, turned: true));

        AssertTaken([turnedOnce], [turnedOnce]);
    }

    [Fact]
    public void TakeStartsANewBatch()
    {
        var turned = Furni(1);
        var moved = Furni(2);
        ChangeInPlace(turned, noAnimation: true, turned: true);
        MoveTile(moved);

        AssertTaken([turned, moved], [turned]);
        Assert.False(_updates.TryTake(out _, out _));

        // Neither the turn, the change in place nor the tile change of the last batch counts now.
        Assert.False(ChangeInPlace(turned, noAnimation: true));
        Assert.False(ChangeInPlace(moved, noAnimation: true));
        Assert.True(ChangeInPlace(moved, noAnimation: true));
        AssertTaken([turned], []);
    }

    [Fact]
    public void TakeWithNothingHeldStillForgetsEarlierChanges()
    {
        var item = Furni(1);
        ChangeInPlace(item, noAnimation: true);
        Assert.True(ChangeInPlace(item, noAnimation: true));
        Assert.False(_updates.TryTake(out _, out _));

        Assert.False(ChangeInPlace(item, noAnimation: true));

        AssertTaken([item], []);
    }

    [Fact]
    public void TakenBatchDoesNotChangeWithLaterWork()
    {
        var first = Furni(1);
        var second = Furni(2);
        ChangeInPlace(first, noAnimation: true, turned: true);
        Assert.True(_updates.TryTake(out var items, out var turned));

        ChangeInPlace(second, noAnimation: true, turned: true);

        Assert.Same(first, Assert.Single(items));
        Assert.Same(first, Assert.Single(turned));
    }

    private bool MoveTile(Item item) => _updates.Defer(item, onItsTile: false, noAnimation: true, turned: false);

    private bool ChangeInPlace(Item item, bool noAnimation, bool turned = false) =>
        _updates.Defer(item, onItsTile: true, noAnimation, turned);

    private void AssertTaken(Item[] expected, Item[] expectedTurned)
    {
        Assert.True(_updates.TryTake(out var items, out var turned));
        Assert.Equal(expected.Select(item => item.Id), items.Select(item => item.Id));
        Assert.Equal(expectedTurned.Select(item => item.Id), turned.Select(item => item.Id).Order());
    }

    private static Item Furni(uint id) => new() { Id = id };
}
