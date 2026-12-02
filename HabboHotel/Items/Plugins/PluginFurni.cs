using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using Plus.HabboHotel.Rooms.Games.Football;
using Plus.Plugin.Protocol;

namespace Plus.HabboHotel.Items.Plugins;

/// <summary>A furni interaction that a plugin brings. The emulator asks the plugin only for the steps it implements.</summary>
internal sealed record PluginInteraction(string Name, string PluginId, FurniHookStep Steps);

/// <summary>A ball that a plugin brings, with its own numbers. A ball needs no plugin process, so it keeps its numbers while the plugin is off.</summary>
internal sealed record PluginBall(string Name, string PluginId, BallParameters Parameters);

/// <summary>The furni interactions and balls of plugins, by interaction name. A write swaps the table, so readers never lock.</summary>
internal static class PluginFurni
{
    private static ImmutableDictionary<string, PluginInteraction> _interactions = ImmutableDictionary.Create<string, PluginInteraction>(StringComparer.OrdinalIgnoreCase);
    private static ImmutableDictionary<string, PluginBall> _balls = ImmutableDictionary.Create<string, PluginBall>(StringComparer.OrdinalIgnoreCase);

    public static ImmutableDictionary<string, PluginInteraction> Interactions => Volatile.Read(ref _interactions);

    public static ImmutableDictionary<string, PluginBall> Balls => Volatile.Read(ref _balls);

    public static bool TryGetInteraction(string? name, [NotNullWhen(true)] out PluginInteraction? interaction)
    {
        interaction = null;

        return !string.IsNullOrEmpty(name) && Interactions.TryGetValue(name, out interaction);
    }

    public static bool TryGetBall(string? name, [NotNullWhen(true)] out PluginBall? ball)
    {
        ball = null;

        return !string.IsNullOrEmpty(name) && Balls.TryGetValue(name, out ball);
    }

    /// <summary>True when a plugin serves the interaction of this furni.</summary>
    public static bool Serves(Item item) => !Interactions.IsEmpty && TryGetInteraction(item.Definition?.InteractionName, out _);

    public static void Add(PluginInteraction interaction) => ImmutableInterlocked.AddOrUpdate(ref _interactions, interaction.Name, interaction, (_, _) => interaction);

    public static void Add(PluginBall ball) => ImmutableInterlocked.AddOrUpdate(ref _balls, ball.Name, ball, (_, _) => ball);

    public static void Remove(string name)
    {
        ImmutableInterlocked.TryRemove(ref _interactions, name, out _);
        ImmutableInterlocked.TryRemove(ref _balls, name, out _);
    }
}
