using Plus.Plugin;

namespace Examples.TeamWired;

public sealed class TeamWiredPlugin : PluginBase;

public static class TeamChoice
{
    public const int Slot = 0;

    private static readonly GameTeam[] Teams = [GameTeam.Red, GameTeam.Green, GameTeam.Blue, GameTeam.Yellow];

    public static ChoiceField Field(string label) => new(label, Slot, Teams.Select(team => team.ToString()).ToList(), 0);

    public static GameTeam Read(WiredHook hook) => Teams[hook.Settings.Numbers[Slot]];
}

[WiredEffect("teamwired_join_team", Needs = HookContext.Actor)]
public sealed class JoinTeam : IWiredEffect
{
    public WiredEditor Editor => WiredEditor.Form(TeamChoice.Field("Team"));

    public void Run(WiredHook hook, RoomActions actions)
    {
        if (hook.Actor is { } actor) {
            actions.JoinTeam(actor.Id, TeamChoice.Read(hook));
        }
    }
}

[WiredCondition("teamwired_actor_in_team", Needs = HookContext.Actor)]
public sealed class ActorInTeam : IWiredCondition
{
    public WiredEditor Editor => WiredEditor.Form(TeamChoice.Field("The actor is in team"));

    public bool Check(WiredHook hook) => hook.Actor?.Team == TeamChoice.Read(hook);
}

[WiredEffect("teamwired_add_score", Needs = HookContext.Actor)]
public sealed class AddScoreToActorTeam : IWiredEffect
{
    private const int PointsSlot = 0;

    public WiredEditor Editor => WiredEditor.Form(new NumberField("Points for the team of the actor", PointsSlot, 1, 100, 1));

    public void Run(WiredHook hook, RoomActions actions)
    {
        if (hook.Actor is { Team: not GameTeam.None } actor) {
            actions.AddScore(actor.Team, hook.Settings.Numbers[PointsSlot]);
        }
    }
}

[WiredEffect("teamwired_teleport_team", Needs = HookContext.PickedFurni | HookContext.Teams)]
public sealed class TeleportTeam : IWiredEffect
{
    public WiredEditor Editor => WiredEditor.Form(TeamChoice.Field("Team"), new FurniPickerField("Teleport to one of these furni", 20));

    public void Run(WiredHook hook, RoomActions actions)
    {
        var team = hook.Teams.FirstOrDefault(info => info.Team == TeamChoice.Read(hook));

        if (team == null || hook.PickedFurni.Count == 0) {
            return;
        }

        foreach (var member in team.Members) {
            actions.Teleport(member, hook.PickedFurni[Random.Shared.Next(hook.PickedFurni.Count)].Id);
        }
    }
}
