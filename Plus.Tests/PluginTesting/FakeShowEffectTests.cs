using Plus.Plugin;
using Plus.Plugin.Testing;
using Xunit;

namespace Plus.Tests.PluginTesting;

public sealed class FakeShowEffectTests
{
    private static async Task<(FakeHotel Hotel, FakePlayer Frank)> Lobby()
    {
        var hotel = await Fake.Start<DemoPlugin>();
        var room = hotel.Rooms.AddRoom(Fake.Lobby);
        var frank = await hotel.InLobby("Frank");
        room.Avatars.Add(new(new(1), frank.Id, "Frank", new(1, 1), 0, 2, GameTeam.None, 0, 0, false));
        room.Avatars.Add(new(new(2), null, "Bot", new(2, 2), 0, 2, GameTeam.None, 0, 0, true));

        return (hotel, frank);
    }

    private static IPlayerActions Actions(FakeHotel hotel) => ((IPlayers)hotel.Services.GetService(typeof(IPlayers))!).Actions;

    private static async Task<int[]> SnapshotEffects(FakeHotel hotel) =>
        [.. (await ((IRooms)hotel.Rooms).SnapshotAsync(Fake.Lobby.Id))!.Avatars.Select(avatar => avatar.Effect)];

    [Fact]
    public async Task AShownEffectIsOnThePlayerAndOnItsAvatarInTheRoomSnapshot()
    {
        var (hotel, frank) = await Lobby();
        await using var _ = hotel;

        await Actions(hotel).ShowEffectAsync(frank.Id, 1001);

        Assert.Equal(1001, frank.ShownEffect);
        Assert.Equal(new[] { 1001, 0 }, await SnapshotEffects(hotel));
        Assert.Empty(frank.Effects);

        await Actions(hotel).ShowEffectAsync(frank.Id, 0);

        Assert.Equal(0, frank.ShownEffect);
        Assert.Equal(new[] { 0, 0 }, await SnapshotEffects(hotel));
    }

    [Fact]
    public async Task AShownEffectEndsWhenThePlayerLeavesTheRoom()
    {
        var (hotel, frank) = await Lobby();
        await using var _ = hotel;

        await Actions(hotel).ShowEffectAsync(frank.Id, 1001);
        await hotel.LeaveRoomAsync(frank);

        Assert.Equal(0, frank.ShownEffect);
    }

    [Fact]
    public async Task AShownEffectChecksTheIdThePlayerAndTheRoom()
    {
        var (hotel, frank) = await Lobby();
        await using var _ = hotel;
        var walker = await hotel.LoginAsync("Walker");
        var gina = hotel.AddPlayer("Gina");

        Assert.Equal(CallError.Invalid, (await Assert.ThrowsAsync<PluginCallException>(() => Actions(hotel).ShowEffectAsync(frank.Id, -1).AsTask())).Error);
        Assert.Equal(CallError.Invalid, (await Assert.ThrowsAsync<PluginCallException>(() => Actions(hotel).ShowEffectAsync(frank.Id, 100_000).AsTask())).Error);
        var noRoom = await Assert.ThrowsAsync<PluginCallException>(() => Actions(hotel).ShowEffectAsync(walker.Id, 1001).AsTask());
        Assert.Equal((CallError.Invalid, "The player is not in a room."), (noRoom.Error, noRoom.Message));
        Assert.Equal(CallError.NotFound, (await Assert.ThrowsAsync<PluginCallException>(() => Actions(hotel).ShowEffectAsync(gina.Id, 1001).AsTask())).Error);
        Assert.Equal(CallError.NotFound, (await Assert.ThrowsAsync<PluginCallException>(() => Actions(hotel).ShowEffectAsync(new(999), 1001).AsTask())).Error);

        await Actions(hotel).ShowEffectAsync(frank.Id, 99_999);
        Assert.Equal(99_999, frank.ShownEffect);
    }
}
