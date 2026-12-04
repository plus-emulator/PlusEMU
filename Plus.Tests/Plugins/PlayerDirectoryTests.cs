using Plus.Plugin.Protocol;
using Plus.PluginHost;
using Xunit;

namespace Plus.Tests.Plugins;

/// <summary>What a plugin process knows about the players who are online.</summary>
public sealed class PlayerDirectoryTests
{
    private static readonly PlayerSnapshot Frank = new(42, "Frank", "hr-100-61", "M", "hello", 15);
    private static readonly PlayerSnapshot Grace = new(43, "Grace", "hr-200-61", "F", "", 0);

    [Fact]
    public void ANewListChangesThePlayersItStillHasAndDropsTheOthers()
    {
        var directory = new PlayerDirectory();
        directory.Replace([Frank, Grace]);
        var frank = directory.Find(42)!;
        var grace = directory.Find(43)!;

        directory.Replace([Frank with { Motto = "new", RoomId = 16 }, new(44, "Hal", "hr-300-61", "M", "", 0)]);

        Assert.Same(frank, directory.Find(42));
        Assert.Equal(("new", 16, true), (frank.Motto, frank.RoomId, frank.IsOnline));
        Assert.Null(directory.Find(43));
        Assert.Equal((false, 0), (grace.IsOnline, grace.RoomId));
        Assert.Equal([42, 44], directory.Online.Select(player => player.Id).Order());
    }

    [Fact]
    public void APlayerWhoLoggedOutTwiceWhileThePluginWasDownIsRememberedAsLastSeen()
    {
        var directory = new PlayerDirectory();

        directory.Remember([Frank, Grace, Frank with { Motto = "later" }]);

        Assert.Equal(("Frank", "later", false), (directory.Of(42).Name, directory.Of(42).Motto, directory.Of(42).IsOnline));
        Assert.Equal("Grace", directory.Of(43).Name);
    }

    [Fact]
    public void AChangeThatArrivesBeforeALateLoginIsKept()
    {
        var directory = new PlayerDirectory();
        directory.Apply(PluginEventType.PlayerChanged, WireCodec.Encode(new PlayerChange(42, "Franky", "hr-2", "F", "new")), 5);
        directory.Apply(PluginEventType.PlayerIdleChanged, WireCodec.Encode(new PlayerIdle(42, true)), 6);

        directory.Apply(PluginEventType.PlayerLoggedIn, WireCodec.Encode(Frank with { RoomId = 0 }), 4);

        var frank = directory.Find(42)!;
        Assert.Equal(("Franky", "hr-2", "F", "new", true), (frank.Name, frank.Look, frank.Gender, frank.Motto, frank.IsIdle));
    }

    [Fact]
    public void AChangeOlderThanTheLoginIsNotKept()
    {
        var directory = new PlayerDirectory();
        directory.Apply(PluginEventType.PlayerChanged, WireCodec.Encode(new PlayerChange(42, "Franky", "hr-2", "F", "new")), 3);

        directory.Apply(PluginEventType.PlayerLoggedIn, WireCodec.Encode(Frank with { RoomId = 0 }), 4);

        Assert.Equal("Frank", directory.Find(42)!.Name);
    }

    [Fact]
    public void AKeptChangeIsForgottenAtALogoutAndAtAFullList()
    {
        var directory = new PlayerDirectory();
        directory.Apply(PluginEventType.PlayerChanged, WireCodec.Encode(new PlayerChange(42, "Franky", "hr-2", "F", "new")), 5);
        directory.Apply(PluginEventType.PlayerChanged, WireCodec.Encode(new PlayerChange(43, "Gracie", "hr-3", "F", "new")), 6);
        directory.Apply(PluginEventType.PlayerLoggedOut, WireCodec.Encode(Frank), 7);
        directory.Replace([], 2);

        directory.Apply(PluginEventType.PlayerLoggedIn, WireCodec.Encode(Frank with { RoomId = 0 }), 4);
        directory.Apply(PluginEventType.PlayerLoggedIn, WireCodec.Encode(Grace), 3);

        Assert.Equal(("Frank", "Grace"), (directory.Find(42)!.Name, directory.Find(43)!.Name));
    }
}
