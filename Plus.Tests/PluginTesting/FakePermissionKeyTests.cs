using Plus.Plugin;
using Plus.Plugin.Testing;
using Xunit;

namespace Plus.Tests.PluginTesting;

public static class DemoKeys
{
    [PermissionKey(Description = "Talks louder")]
    public const string Loud = "demo.loud";

    [PermissionKey(Description = "Extra lines per day", HasNumber = true)]
    public const string Lines = "demo.lines";
}

[Command("rights")]
public sealed class RightsCommand : ICommand
{
    public ValueTask ExecuteAsync(CommandContext context)
    {
        context.Reply($"loud={context.Player.Has(DemoKeys.Loud)} lines={context.Player.Number(DemoKeys.Lines, 1)}");

        return ValueTask.CompletedTask;
    }
}

[PermissionKey]
public sealed class KeylessClass;

public sealed class FakePermissionKeyTests
{
    [Fact]
    public async Task AConstFieldDeclaresItsValueAsTheKey()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(DemoKeys), typeof(RightsCommand));
        var frank = await hotel.InLobby("Frank");

        frank.Grant(DemoKeys.Loud);
        frank.SetNumber(DemoKeys.Lines, 5);
        await hotel.SayAsync(frank, ":rights");

        Assert.Equal("loud=True lines=5", frank.Whispers[^1]);
    }

    [Fact]
    public async Task AKeyWithoutATextOnAClassStopsTheStart()
    {
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Fake.Start<DemoPlugin>(typeof(KeylessClass)));

        Assert.Contains("KeylessClass", error.Message);
        Assert.Contains("const string", error.Message);
    }
}
