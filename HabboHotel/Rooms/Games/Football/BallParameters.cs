using System.Collections.Immutable;
using System.Globalization;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.Plugins;

namespace Plus.HabboHotel.Rooms.Games.Football;

/// <summary>The numbers of a ball. <see cref="Default"/> holds the numbers of the hotel's own balls.</summary>
internal sealed record BallParameters
{
    public static readonly BallParameters Default = new();

    /// <summary>A hockey puck slides nine tiles.</summary>
    public static readonly BallParameters Puck = new() { KickPower = 9 };

    public int KickPower { get; init; } = 6;
    public int DribblePower { get; init; } = 1;
    public int StepMilliseconds { get; init; } = 500;

    /// <summary>The furni state for each speed, from speed 0 up. Empty: the speed digit times 11, as "55" down to "11".</summary>
    public ImmutableArray<string> States { get; init; } = [];

    public int AvatarPass { get; init; } = 1;
    public int AvatarStop { get; init; } = 1;
    public int AvatarBounce { get; init; } = 1;
    public int MaxTurns { get; init; } = 2;
    public int GoalFlashMilliseconds { get; init; } = 2000;

    /// <summary>The numbers of a plugin ball, or of the hotel's own ball.</summary>
    public static BallParameters For(Item ball) =>
        PluginFurni.TryGetBall(ball.Definition.InteractionName, out var plugin) ? plugin.Parameters
        : ball.Definition.ItemName.StartsWith("es_puck", StringComparison.Ordinal) ? Puck : Default;

    public string State(int speed) => States.IsDefaultOrEmpty
        ? (speed * 11).ToString(CultureInfo.InvariantCulture)
        : States[Math.Clamp(speed, 0, States.Length - 1)];
}
