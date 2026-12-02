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
}
