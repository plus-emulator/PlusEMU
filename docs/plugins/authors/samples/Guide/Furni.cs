using Plus.Plugin;

namespace Guide;

#region interaction
[FurniInteraction("guide_lamp")]
[FurniDefinition("guide_lamp", PublicName = "Guide lamp", CanStack = false)]
public sealed class GuideLamp : IFurniInteraction
{
    public void OnUse(FurniUse use, RoomActions actions)
    {
        if (use.HasRights) {
            actions.SetState(use.Furni.Id, use.Furni.State == "1" ? "0" : "1");
        }
        else {
            actions.Whisper(use.Avatar.Id, "Only a player with rights can switch this lamp.");
        }
    }

    public void OnWalkOn(FurniStep step, RoomActions actions) => actions.Effect(step.Avatar.Id, 12);

    public void OnWalkOff(FurniStep step, RoomActions actions) => actions.Effect(step.Avatar.Id, 0);
}
#endregion

#region helicopter
[FurniInteraction("guide_helicopter")]
[FurniDefinition("guide_helicopter", PublicName = "Helicopter", Width = 2, Length = 2, CanWalk = true)]
public sealed class Helicopter : IFurniInteraction
{
    public void OnUse(FurniUse use, RoomActions actions)
    {
        var takeOff = use.Furni.State != "flying";
        actions.SetState(use.Furni.Id, takeOff ? "flying" : "landed");
        actions.Say(use.Avatar.Id, takeOff ? "Lift off!" : "Touch down.");
    }

    public void OnWalkOn(FurniStep step, RoomActions actions) => actions.Effect(step.Avatar.Id, 70);

    public void OnWalkOff(FurniStep step, RoomActions actions) => actions.Effect(step.Avatar.Id, 0);
}
#endregion

#region ball
[FurniBall("guide_ball")]
[FurniDefinition("guide_ball", PublicName = "Guide ball", CanWalk = true, CanStack = false)]
public sealed class GuideBall(ISettings<GuideSettings> settings) : IFurniBall
{
    public BallParameters Parameters => new()
    {
        KickPower = settings.Value.BallKickPower,
        StepMilliseconds = 400,
        States = ["0", "5", "4", "3", "2", "1"],
        AvatarBounce = 2,
    };
}
#endregion

#region goal
public sealed class GoalBell(IRooms rooms, IPlayers players, TimeProvider clock) : IEventHandler<BallScored>
{
    public async ValueTask HandleAsync(BallScored e, EventContext context)
    {
        if (e.Ball.ItemName != "guide_ball") {
            return;
        }

        // Rings the bell trigger of this plugin in the room, with the team as the key.
        await rooms.FireTriggerAsync<Bell>(e.RoomId, key: (int)e.Team);

        if (e.Player != null) {
            await players.Actions.GiveCurrencyAsync(e.Player.Id, Currency.Duckets, 5, $"goal:{e.RoomId}:{e.Ball.Id}:{e.Player.Id}:{clock.GetUtcNow():yyyyMMddHHmm}");
        }
    }
}
#endregion
