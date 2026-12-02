using Plus.Plugin.Protocol;
using Plus.PluginHost;
using Xunit;

namespace Plus.Tests.Plugins;

/// <summary>
/// The rights of players in a plugin process. Rights are taken in when their message arrives. A list of players or a logout
/// is handled later, on the queue of the plugin, and must not remove rights that are newer than it.
/// </summary>
public sealed class PlayerRightsStoreTests
{
    private static PlayerRightsStore Store()
    {
        var store = new PlayerRightsStore();
        store.Declare(["keeper.vip"]);

        return store;
    }

    private static PlayerRightsRow Vip(int player) => new(player, ["keeper.vip"], []);

    [Fact]
    public void AListDoesNotRemoveRightsThatArrivedAfterIt()
    {
        var store = Store();
        store.Take([Vip(41)]);
        var listArrived = store.Now;
        store.Take([Vip(42)]);

        store.Keep([], listArrived);

        Assert.False(store.Has(41, "keeper.vip"));
        Assert.True(store.Has(42, "keeper.vip"));
    }

    [Fact]
    public void ALogoutRemovesTheRightsOfThePlayerUnlessTheyAreNewer()
    {
        var store = Store();
        store.Take([Vip(41), Vip(42)]);
        var logoutArrived = store.Now;

        // Player 42 logged in again before the plugin handled the logout.
        store.Take([Vip(42)]);
        store.Forget(41, logoutArrived);
        store.Forget(42, logoutArrived);

        Assert.False(store.Has(41, "keeper.vip"));
        Assert.True(store.Has(42, "keeper.vip"));
    }

    [Fact]
    public void AKeyThatThePluginDidNotDeclareIsRefusedAlsoForAPlayerWithoutRights()
    {
        var store = Store();

        Assert.Throws<InvalidOperationException>(() => store.Has(42, "keeper.other"));
        Assert.Throws<InvalidOperationException>(() => store.Number(42, "keeper.other", 3));
        Assert.False(store.Has(42, "keeper.vip"));
    }
}
