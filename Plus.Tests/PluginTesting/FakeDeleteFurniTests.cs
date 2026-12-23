using Plus.Plugin;
using Plus.Plugin.Testing;
using Xunit;

namespace Plus.Tests.PluginTesting;

public sealed class FakeDeleteFurniTests
{
    [Fact]
    public async Task DeletedFurniLeaveTheInventory()
    {
        await using var hotel = await Fake.Start<DemoPlugin>();
        var frank = await hotel.LoginAsync("Frank");
        var ids = frank.AddInventoryFurni(202, 3);

        Assert.Equal(3, await Players(hotel).CountFurniAsync(frank.Id, 202));
        Assert.True(await Players(hotel).Actions.DeleteFurniAsync(frank.Id, [ids[0], ids[2]]));

        Assert.Equal(1, await Players(hotel).CountFurniAsync(frank.Id, 202));
        Assert.Equal([ids[1]], frank.InventoryFurni.Keys);
    }

    [Fact]
    public async Task OneFurniOutsideTheOwnInventoryStopsTheWholeDelete()
    {
        await using var hotel = await Fake.Start<DemoPlugin>();
        var frank = await hotel.LoginAsync("Frank");
        var gemma = await hotel.LoginAsync("Gemma");
        var mine = frank.AddInventoryFurni(202, 2);
        var hers = gemma.AddInventoryFurni(202);
        var actions = Players(hotel).Actions;

        Assert.False(await actions.DeleteFurniAsync(frank.Id, [mine[0], hers[0]]));
        Assert.False(await actions.DeleteFurniAsync(frank.Id, [mine[0], new FurniId(999)]));

        Assert.Equal(2, frank.InventoryFurni.Count);
        Assert.Single(gemma.InventoryFurni);
    }

    [Fact]
    public async Task APlayerWhoTradesKeepsTheFurni()
    {
        await using var hotel = await Fake.Start<DemoPlugin>();
        var frank = await hotel.LoginAsync("Frank");
        var ids = frank.AddInventoryFurni(202);
        frank.IsTrading = true;

        Assert.False(await Players(hotel).Actions.DeleteFurniAsync(frank.Id, ids));

        Assert.Single(frank.InventoryFurni);
    }

    [Fact]
    public async Task ADeleteNeedsAnOnlinePlayerAndOneTo500DifferentFurni()
    {
        await using var hotel = await Fake.Start<DemoPlugin>();
        var frank = await hotel.LoginAsync("Frank");
        var ids = frank.AddInventoryFurni(202, 501);
        var actions = Players(hotel).Actions;

        Assert.Equal(CallError.Invalid, (await Assert.ThrowsAsync<PluginCallException>(() => actions.DeleteFurniAsync(frank.Id, []).AsTask())).Error);
        Assert.Equal(CallError.Invalid, (await Assert.ThrowsAsync<PluginCallException>(() => actions.DeleteFurniAsync(frank.Id, ids).AsTask())).Error);
        Assert.Equal(CallError.Invalid, (await Assert.ThrowsAsync<PluginCallException>(() => actions.DeleteFurniAsync(frank.Id, [ids[0], ids[0]]).AsTask())).Error);

        await hotel.LogoutAsync(frank);

        Assert.Equal(CallError.NotFound, (await Assert.ThrowsAsync<PluginCallException>(() => actions.DeleteFurniAsync(frank.Id, [ids[0]]).AsTask())).Error);
        Assert.Equal(501, frank.InventoryFurni.Count);
    }

    private static IPlayers Players(FakeHotel hotel) => (IPlayers)hotel.Services.GetService(typeof(IPlayers))!;
}
