using Plus.Plugin;

namespace Examples.CustomBall;

public sealed class CustomBallPlugin : PluginBase;

[Settings]
public sealed class BallSettings
{
    public int KickPower { get; set; } = 8;
    public int StepMilliseconds { get; set; } = 350;
    public int MaxBounces { get; set; } = 3;
}

[FurniBall("customball_ball")]
public sealed class Ball(ISettings<BallSettings> settings) : IFurniBall
{
    public BallParameters Parameters => new()
    {
        KickPower = settings.Value.KickPower,
        DribblePower = 2,
        StepMilliseconds = settings.Value.StepMilliseconds,
        States = ["0", "8", "7", "6", "5", "4", "3", "2", "1"],
        AvatarBounce = 2,
        MaxTurns = settings.Value.MaxBounces,
    };
}
