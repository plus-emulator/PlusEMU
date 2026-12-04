using Plus.Plugin;

namespace Guide;

#region effect
[WiredEffect("guide_give_points", Needs = HookContext.Actor)]
public sealed class GivePointsEffect(IPluginQueue queue, Points points) : IWiredEffect
{
    private static readonly NumberField Amount = new("Points", 0, 1, 100, 10);

    public WiredEditor Editor => WiredEditor.Form(Amount, new AvatarSourceField("Give to"), new DelayField("Delay"));

    public void Run(WiredHook hook, RoomActions actions)
    {
        if (hook.Actor is not { PlayerId: { } player } actor) {
            return;
        }

        var amount = hook.Settings.Number(Amount.Slot, Amount.Default);
        actions.Whisper(actor.Id, $"You got {amount} points.");

        // A box cannot make calls. The queue writes the points after the box has answered.
        queue.Post(async _ => await points.AddAsync(player, amount));
    }
}
#endregion

#region condition
[WiredCondition("guide_visited_often", Needs = HookContext.Actor)]
public sealed class VisitedOften(IPlayers players) : IWiredCondition
{
    private static readonly NumberField MinVisits = new("Visits at least", 0, 1, 1000, 5);

    public WiredEditor Editor => WiredEditor.Form(MinVisits);

    public bool Check(WiredHook hook) =>
        hook.Actor?.PlayerId is { } id && players.Find(id) is { } player && player.Data<Visits>().Count >= hook.Settings.Number(MinVisits.Slot, MinVisits.Default);
}
#endregion

#region trigger
[WiredTrigger("guide_bell", MatchSlot = 0)]
public sealed class Bell : IWiredTrigger
{
    public WiredEditor Editor => WiredEditor.Form(new NumberField("Bell", 0, 1, 9, 1));
}

[WiredEffect("guide_ring_bell", Needs = HookContext.Actor)]
public sealed class RingBell : IWiredEffect
{
    public WiredEditor Editor => WiredEditor.Form(new NumberField("Bell", 0, 1, 9, 1));

    public void Run(WiredHook hook, RoomActions actions) => actions.FireTrigger<Bell>(hook.Actor?.Id, key: hook.Settings.Number(0, 1));
}
#endregion
