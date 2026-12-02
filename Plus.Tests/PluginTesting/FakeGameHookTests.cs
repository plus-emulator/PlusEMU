using Plus.Plugin;
using Plus.Plugin.Testing;
using Xunit;

namespace Plus.Tests.PluginTesting;

public sealed class FurniGuard : IHook<FurniUsing>, IHook<FurniPlacing>, IHook<FurniMoving>
{
    public void Handle(FurniUsing e)
    {
        if (e.Furni.InteractionName == "locked") {
            e.Cancel("This furni is locked.");
        }
    }

    public void Handle(FurniPlacing e)
    {
        if (e.Tile.X == 0) {
            e.Cancel("Not by the wall.");
        }
    }

    public void Handle(FurniMoving e)
    {
        if (e.Target.X == 0) {
            e.Cancel();
        }
    }
}

public sealed class FurniLog : IEventHandler<FurniUsed>, IEventHandler<FurniPlaced>, IEventHandler<FurniMoved>, IEventHandler<FurniRotated>, IEventHandler<PurchaseCompleted>
{
    public List<string> Seen { get; } = [];

    public ValueTask HandleAsync(FurniUsed e, EventContext context) => Add($"used {e.Furni.Id}");

    public ValueTask HandleAsync(FurniPlaced e, EventContext context) => Add($"placed {e.Furni.ItemName} at {e.Furni.Tile.X},{e.Furni.Tile.Y} turned {e.Furni.Rotation} by {e.Player.Name}");

    public ValueTask HandleAsync(FurniMoved e, EventContext context) => Add($"moved {e.Furni.Id} from {e.From.X},{e.From.Y} to {e.Furni.Tile.X},{e.Furni.Tile.Y}");

    public ValueTask HandleAsync(FurniRotated e, EventContext context) => Add($"turned {e.Furni.Id} from {e.OldRotation} to {e.Furni.Rotation}");

    public ValueTask HandleAsync(PurchaseCompleted e, EventContext context) => Add($"bought {e.Amount} {e.OfferName} for {e.Credits}");

    private ValueTask Add(string line)
    {
        Seen.Add(line);

        return ValueTask.CompletedTask;
    }
}

public sealed class ShopGuard : IHook<Purchasing>, IHook<RoomEntering>
{
    public void Handle(Purchasing e)
    {
        if (e.Amount > 5) {
            e.Cancel("At most 5 at a time.");
        }
    }

    public void Handle(RoomEntering e)
    {
        if (e.Room.Name == "Vault") {
            e.Cancel("The vault is closed.");
        }
    }
}

[HookOptions(CancelOnError = true)]
public sealed class StrictShop : IHook<Purchasing>
{
    public void Handle(Purchasing e) => throw new InvalidOperationException("shop broke");
}

[HookOptions(Priority = 1)]
public sealed class SecondShop : IHook<Purchasing>
{
    public void Handle(Purchasing e) => e.Cancel("second");
}

[HookOptions(Priority = 0)]
public sealed class FirstShop : IHook<Purchasing>
{
    public void Handle(Purchasing e) => e.Cancel("first");
}

public sealed class EntryLog : IEventHandler<PlayerEnteredRoom>, IEventHandler<PlayerLeftRoom>
{
    public List<string> Seen { get; } = [];

    public ValueTask HandleAsync(PlayerEnteredRoom e, EventContext context)
    {
        Seen.Add($"entered {e.Room.Name}");

        return ValueTask.CompletedTask;
    }

    public ValueTask HandleAsync(PlayerLeftRoom e, EventContext context)
    {
        Seen.Add($"left {e.RoomId}");

        return ValueTask.CompletedTask;
    }
}

public sealed class MadeAtStart : IHook<PlayerChatting>
{
    public MadeAtStart(IPluginLog log) => log.Info("hook made");

    public void Handle(PlayerChatting e) { }
}

public sealed class CannotBeMade : IHook<FurniUsing>
{
    public CannotBeMade() => throw new InvalidOperationException("no constructor today");

    public void Handle(FurniUsing e) { }
}

public sealed class FakeGameHookTests
{
    private static readonly FurniInfo Chair = new(new(50), 10, "chair", "default", new(3, 3), 1, 1, 1.0, 2, "0", new(1));
    private static readonly FurniInfo Safe = Chair with { Id = new(51), InteractionName = "locked" };
    private static readonly FurniDefinition Lamp = new(20, "lamp", "Lamp", FurniKind.Floor, 2020, "default", 1, 2, 1.5, true, false, false);

    [Fact]
    public async Task AFurniUseHookStopsTheUseWithAWhisper()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(FurniGuard), typeof(FurniLog));
        var frank = await hotel.InLobby("Frank");

        Assert.Equal(new HookResult(false, "This furni is locked."), await hotel.UseFurniAsync(frank, Safe));
        Assert.Equal(new HookResult(true, ""), await hotel.UseFurniAsync(frank, Chair));

        Assert.Equal(["This furni is locked."], frank.Whispers);
        Assert.Empty(frank.Alerts);
        Assert.Equal(["used 50"], Log(hotel).Seen);
    }

    [Fact]
    public async Task APlacedFurniIsToldWithItsTileAndRotation()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(FurniGuard), typeof(FurniLog));
        var frank = await hotel.InLobby("Frank");

        Assert.False((await hotel.PlaceFurniAsync(frank, Lamp, new(0, 4))).Allowed);
        Assert.True((await hotel.PlaceFurniAsync(frank, Lamp, new(2, 4), 2)).Allowed);

        Assert.Equal(["Not by the wall."], frank.Whispers);
        Assert.Equal(["placed lamp at 2,4 turned 2 by Frank"], Log(hotel).Seen);
    }

    [Fact]
    public async Task AMoveIsToldAsAMoveAndATurnAndAStopWithoutReasonShowsNothing()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(FurniGuard), typeof(FurniLog));
        var frank = await hotel.InLobby("Frank");

        Assert.Equal(new HookResult(false, ""), await hotel.MoveFurniAsync(frank, Chair, new(0, 3), 2));
        Assert.True((await hotel.MoveFurniAsync(frank, Chair, new(5, 6), 4)).Allowed);
        Assert.True((await hotel.MoveFurniAsync(frank, Chair, new(3, 3), 6)).Allowed);

        Assert.Empty(frank.Whispers);
        Assert.Equal(["moved 50 from 3,3 to 5,6", "turned 50 from 2 to 4", "turned 50 from 2 to 6"], Log(hotel).Seen);
    }

    [Fact]
    public async Task APurchaseHookStopsTheBuyWithAnAlert()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(ShopGuard), typeof(FurniLog));
        var frank = await hotel.LoginAsync("Frank");

        Assert.Equal(new HookResult(false, "At most 5 at a time."), await hotel.PurchaseAsync(frank, 3, 77, "rare_dragon", 6, 500));
        Assert.True((await hotel.PurchaseAsync(frank, 3, 77, "rare_dragon", 2, 100)).Allowed);

        Assert.Equal(["At most 5 at a time."], frank.Alerts);
        Assert.Empty(frank.Whispers);
        Assert.Equal(["bought 2 rare_dragon for 100"], Log(hotel).Seen);
    }

    [Fact]
    public async Task ARoomEntryHookKeepsThePlayerOutWithAnAlert()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(ShopGuard), typeof(EntryLog));
        var frank = await hotel.InLobby("Frank");

        var result = await hotel.EnterRoomAsync(frank, new(new(9), "Vault", new(1), "Owner"));

        Assert.Equal(new HookResult(false, "The vault is closed."), result);
        Assert.Null(frank.RoomId);
        Assert.Equal(["The vault is closed."], frank.Alerts);
        Assert.Equal(["entered Lobby", "left 7"], ((EntryLog)hotel.Services.GetService(typeof(EntryLog))!).Seen);
    }

    [Fact]
    public async Task GameHooksFollowPriorityAndCancelOnError()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(SecondShop), typeof(FirstShop));
        var frank = await hotel.LoginAsync("Frank");

        Assert.Equal(new HookResult(false, "first"), await hotel.PurchaseAsync(frank, 1, 1, "x"));

        await using var strict = await Fake.Start<DemoPlugin>(options => options.ThrowFailures = false, typeof(StrictShop));
        var ann = await strict.LoginAsync("Ann");

        Assert.Equal(new HookResult(false, ""), await strict.PurchaseAsync(ann, 1, 1, "x"));
        Assert.Equal("hook Purchasing in StrictShop", Assert.Single(strict.Failures).What);
        Assert.Empty(ann.Alerts);
    }

    [Fact]
    public async Task HookClassesAreMadeWhenThePluginStarts()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(MadeAtStart), typeof(CannotBeMade));

        Assert.Equal(new LogLine(PluginLogLevel.Info, "hook made"), hotel.Log[0]);
        Assert.Contains(hotel.Log, line => line.Level == PluginLogLevel.Warning
            && line.Message.StartsWith("The hook class CannotBeMade could not be made at the start. Its first answer may come late:", StringComparison.Ordinal));
    }

    private static FurniLog Log(FakeHotel hotel) => (FurniLog)hotel.Services.GetService(typeof(FurniLog))!;
}
