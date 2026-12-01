using Plus.Plugin;

namespace Examples.CustomBall;

public sealed class CustomBallPlugin : PluginBase;

[Settings]
public sealed class BallSettings
{
    public int KickPower { get; set; } = 8;
    public int StepMilliseconds { get; set; } = 350;
    public int MaxTurns { get; set; } = 3;
}

[FurniBall("customball_ball")]
[FurniDefinition("customball_ball", PublicName = "Custom ball", CanWalk = true, CanStack = false)]
public sealed class Ball(ISettings<BallSettings> settings) : IFurniBall
{
    public BallParameters Parameters => new()
    {
        KickPower = settings.Value.KickPower,
        DribblePower = 2,
        StepMilliseconds = settings.Value.StepMilliseconds,
        States = ["0", "8", "7", "6", "5", "4", "3", "2", "1"],
        AvatarBounce = 2,
        MaxTurns = settings.Value.MaxTurns,
    };
}
