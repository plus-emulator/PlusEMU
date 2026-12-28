using System.Reflection;
using Microsoft.Extensions.Logging.Abstractions;
using Plus.Plugins;
using Xunit;

namespace Plus.Tests.Plugins;

/// <summary>A plugin on a hotel that has no catalogue and no word filter.</summary>
[Collection(nameof(PluginProcessTests))]
public sealed class PluginMissingHotelPartTests
{
    [Theory]
    [InlineData("catalog", "pages")]
    [InlineData("catalog", "revision")]
    [InlineData("filter", "check - hello")]
    public async Task ACallForAPartThatTheHotelDoesNotHaveIsUnavailable(string command, string arguments)
    {
        await using var harness = new PluginHarness(environment: WithoutCatalogueAndFilter).Add("roomer");
        harness.Hotel.Online.Add(PluginHarness.Frank);
        await harness.Started();

        Assert.Equal("error Unavailable", harness.RunAndRead("roomer", command, arguments.Split(' ')));
        Assert.Equal(PluginState.Active, harness.Status("roomer").State);
    }

    /// <summary>The fake hotel, but the catalogue and the word filter are those of a real hotel environment that was given neither.</summary>
    private static IPluginEnvironment WithoutCatalogueAndFilter(FakeHotel rest)
    {
        var environment = DispatchProxy.Create<IPluginEnvironment, SplitEnvironment>();
        var split = (SplitEnvironment)(object)environment;
        split.Rest = rest;
        split.Bare = new HotelPluginEnvironment(null!, TestGameClientManager.Empty, TestRoomSettings.Empty, TestLanguageManager.RoomItems, NullLoggerFactory.Instance);

        return environment;
    }

    public class SplitEnvironment : DispatchProxy
    {
        internal object Rest { get; set; } = null!;
        internal object Bare { get; set; } = null!;

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            var bare = targetMethod!.Name is nameof(IPluginEnvironment.CatalogPages) or nameof(IPluginEnvironment.CatalogRevision) or nameof(IPluginEnvironment.FilterText);

            return targetMethod.Invoke(bare ? Bare : Rest, BindingFlags.DoNotWrapExceptions, null, args, null);
        }
    }
}
