using Plus.Plugin;
using Plus.Plugin.Testing;

namespace Plus.Tests.PluginTesting;

/// <summary>Starts the fake hotel with one small plugin of these tests. The test assembly holds many plugins, so each test names its classes.</summary>
internal static class Fake
{
    public static readonly RoomInfo Lobby = new(new(7), "Lobby", new(1), "Owner");

    public static Task<FakeHotel> Start<TPlugin>(params Type[] classes) where TPlugin : PluginBase, new() => Start<TPlugin>(_ => { }, classes);

    public static Task<FakeHotel> Start<TPlugin>(Action<FakeHotelOptions> configure, params Type[] classes) where TPlugin : PluginBase, new() =>
        FakeHotel.StartAsync<TPlugin>(options =>
        {
            options.PluginId = "demo";
            options.Classes = classes;
            configure(options);
        });

    /// <summary>A player who is online and stands in the lobby.</summary>
    public static async Task<FakePlayer> InLobby(this FakeHotel hotel, string name)
    {
        var player = await hotel.LoginAsync(name);
        await hotel.EnterRoomAsync(player, Lobby);

        return player;
    }
}

public sealed class DemoPlugin : PluginBase;
