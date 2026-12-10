using System.Drawing;
using Plus.HabboHotel.Items;

namespace Plus.HabboHotel.Rooms.PathFinding;

internal sealed record PendingRollerLanding(Point Destination, long Revision, Item Roller);

public sealed class ActorTickService(Room room)
{
    private readonly TransportLandingService _landings = new(room);

    public bool BeforeMovement(RoomUser actor)
    {
        if (!room.GetRoomUserManager().ValidateMovementActor(actor)) {
            return false;
        }

        actor.CompleteWake();
        actor.CompletePostureActions();
        actor.IdleTime++;
        actor.HandleSpamTicks();
        // A sign lasts its own time while the avatar stands still too.
        room.GetRoomUserManager().UpdateSignStatus(actor);

        if (!actor.IsBot && actor.Temporary == null && !actor.IsAsleep && room.Behavior.IdleSleepTicks is { } sleepTicks && actor.IdleTime >= sleepTicks) {
            actor.FallAsleep(room);
        }

        if (actor.CarryItemId > 0 && --actor.CarryTimer <= 0) {
            actor.CarryItem(0);
        }

        if (room.GotFreeze()) {
            room.GetFreeze().CycleUser(actor);
        }

        // The standing avatar of a user or bot gets a UserUpdate one room tick after a roller slide and a second one tick later.
        if (actor.IsRolling && actor.RollerDelay-- <= 0) {
            Land(actor);
        }
        else if (actor.RollerSettling && !actor.IsRolling) {
            actor.RollerSettling = false;
            actor.UpdateNeeded = true;
        }

        return true;
    }
    private void Land(RoomUser actor)
    {
        actor.IsRolling = false;
        actor.UpdateNeeded = true;
        actor.RollerSettling = true;
        LandRoller(actor);
    }
    private void LandRoller(RoomUser actor)
    {
        var landing = actor.PendingLanding;
        actor.PendingLanding = null;

        if (landing == null) {
            return;
        }

        // Walks Off always fires for the roller the user left. Walks On needs the user to still be at the landing.
        var stillLanded = actor.Movement.LocationRevision == landing.Revision && actor.Movement.State == NavState.Active
            && !actor.IsWalking && actor.Movement.PendingCount == 0;
        _landings.TriggerWalkOff(actor, landing.Roller);

        if (stillLanded && actor.Movement.LocationRevision == landing.Revision && actor.Movement.State == NavState.Active) {
            _landings.TriggerWalkOn(actor, landing.Destination);
        }
    }
    public void EndCycle()
    {
        var manager = room.GetRoomUserManager();
        var humans = manager.GetUserList().Count(actor => actor.Movement.State == NavState.Active
            && (!actor.IsBot || actor.BotAi == null));

        if (manager.UserCount != humans) {
            manager.UpdateUserCount(humans);
        }
    }
    public void AfterMovement(RoomUser actor)
    {
        if (actor.PendingVendingEffect > 0 && actor.SetStep) {
            var effect = actor.PendingVendingEffect;
            actor.PendingVendingEffect = 0;

            if (actor.CurrentEffect != effect) {
                actor.ApplyEffect(effect);
                actor.RoomEffect = effect;
            }
        }

        if (actor.RidingHorse && !actor.IsBot && actor.GetClient()?.GetHabbo()?.Effects is { } effects && effects.CurrentEffect != actor.RidingEffect) {
            actor.ApplyEffect(actor.RidingEffect);
        }

        if (actor.IsBot && actor.BotAi != null) {
            actor.BotAi.OnTimerTick();
        }
    }
}
