using Plus.Plugin;

namespace Plus.Tests.Plugins.Furnisher;

/// <summary>Furni for the tests: an interaction that answers every step, a slow one, a ball with numbers from a setting, and furniture rows.</summary>
public sealed class FurnisherPlugin : PluginBase;

[Settings]
public sealed class BallSettings
{
    public int KickPower { get; set; } = 8;
}

/// <summary>Writes what each step brought into the state of the furni, or gives the avatar a hand item, so a test can read it.</summary>
[FurniInteraction("furnisher_lamp")]
[FurniDefinition("furnisher_lamp", PublicName = "Lamp", Width = 2, CanStack = false)]
public sealed class Lamp : IFurniInteraction
{
    public void OnUse(FurniUse use, RoomActions actions) => actions.SetState(use.Furni.Id, $"use {use.Avatar.Name} {use.Request} {use.HasRights}");

    public void OnWalkOn(FurniStep step, RoomActions actions) => actions.HandItem(step.Avatar.Id, 11);

    public void OnWalkOff(FurniStep step, RoomActions actions) => actions.HandItem(step.Avatar.Id, 12);

    public void OnPlace(FurniPlacement placement, RoomActions actions) => actions.SetState(placement.Furni.Id, $"placed by {placement.PlayerId}");

    public void OnMove(FurniMove move, RoomActions actions) =>
        actions.SetState(move.Furni.Id, $"moved from {move.From.X},{move.From.Y},{move.FromRotation} to {move.Furni.Tile.X},{move.Furni.Tile.Y},{move.Furni.Rotation} by {move.PlayerId}");
}

/// <summary>Implements only the use step, and answers after the time limit.</summary>
[FurniInteraction("furnisher_slow")]
[FurniDefinition("furnisher_slow", PublicName = "Slow")]
public sealed class Slow : IFurniInteraction
{
    public void OnUse(FurniUse use, RoomActions actions)
    {
        Thread.Sleep(3000);
        actions.SetState(use.Furni.Id, "late");
    }
}

[FurniBall("furnisher_ball")]
[FurniDefinition("furnisher_ball", PublicName = "Ball", CanWalk = true, CanStack = false)]
public sealed class Ball(ISettings<BallSettings> settings) : IFurniBall
{
    public BallParameters Parameters => new()
    {
        KickPower = settings.Value.KickPower,
        StepMilliseconds = 300,
        States = ["0", "a", "b", "c", "d", "e", "f", "g", "h"],
        AvatarBounce = 3,
    };
}

/// <summary>Writes each goal to the log of the plugin.</summary>
public sealed class Goals(IPluginLog log) : IEventHandler<BallScored>
{
    public ValueTask HandleAsync(BallScored e, EventContext context)
    {
        log.Info($"goal {e.RoomId} {e.Ball.ItemName} {e.Team} {e.Player?.Name ?? "nobody"}");

        return ValueTask.CompletedTask;
    }
}

/// <summary>A ball whose numbers the emulator refuses.</summary>
[FurniBall("furnisher_flat")]
public sealed class Flat : IFurniBall
{
    public BallParameters Parameters => new() { KickPower = 0 };
}

/// <summary>A ball with a wall row. A ball lies on the floor, so the emulator refuses the row and keeps the ball.</summary>
[FurniBall("furnisher_wallball")]
[FurniDefinition("furnisher_wallball", Kind = FurniKind.Wall)]
public sealed class WallBall : IFurniBall
{
    public BallParameters Parameters => new();
}

/// <summary>A name of another plugin. The emulator refuses it.</summary>
[FurniInteraction("other_lamp")]
public sealed class Foreign : IFurniInteraction
{
    public void OnUse(FurniUse use, RoomActions actions) { }
}

/// <summary>A furniture row without an interaction, a ball or a Wired box on its class. The plugin process leaves it out.</summary>
[FurniDefinition("furnisher_plain")]
public sealed class Plain;
