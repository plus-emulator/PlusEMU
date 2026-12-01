using Plus.Plugin;

namespace Examples.TeamWired;

public sealed class TeamWiredPlugin : PluginBase;

[WiredEffect("teamwired_join_team", Needs = HookContext.Actor)]
[FurniDefinition("teamwired_join_team", PublicName = "Effect: join a team")]
public sealed class JoinTeam : IWiredEffect
{
    private static readonly TeamField Team = new("Team", 0);

    public WiredEditor Editor => WiredEditor.Form(Team);

    public void Run(WiredHook hook, RoomActions actions)
    {
        var team = hook.Settings.Team(Team.Slot);

        if (hook.Actor is { } actor && team != GameTeam.None) {
            actions.JoinTeam(actor.Id, team);
        }
    }
}

[WiredCondition("teamwired_actor_in_team", Needs = HookContext.Actor)]
[FurniDefinition("teamwired_actor_in_team", PublicName = "Condition: actor is in a team")]
public sealed class ActorInTeam : IWiredCondition
{
    private static readonly TeamField Team = new("The actor is in team", 0);

    public WiredEditor Editor => WiredEditor.Form(Team);

    public bool Check(WiredHook hook) => hook.Actor is { } actor && actor.Team != GameTeam.None && actor.Team == hook.Settings.Team(Team.Slot);
}

[WiredEffect("teamwired_add_score", Needs = HookContext.Actor)]
[FurniDefinition("teamwired_add_score", PublicName = "Effect: give points to the team of the actor")]
public sealed class AddScoreToActorTeam : IWiredEffect
{
    private static readonly NumberField Points = new("Points for the team of the actor", 0, 1, 100, 1);

    public WiredEditor Editor => WiredEditor.Form(Points);

    public void Run(WiredHook hook, RoomActions actions)
    {
        if (hook.Actor is { Team: not GameTeam.None } actor) {
            actions.AddScore(actor.Team, hook.Settings.Number(Points.Slot, Points.Default));
        }
    }
}

[WiredEffect("teamwired_teleport_team", Needs = HookContext.PickedFurni | HookContext.Teams)]
[FurniDefinition("teamwired_teleport_team", PublicName = "Effect: teleport a team")]
public sealed class TeleportTeam : IWiredEffect
{
    private static readonly TeamField Team = new("Team", 0);

    public WiredEditor Editor => WiredEditor.Form(Team, new FurniPickerField("Teleport to one of these furni", 20));

    public void Run(WiredHook hook, RoomActions actions)
    {
        var team = hook.Teams.FirstOrDefault(info => info.Team == hook.Settings.Team(Team.Slot));

        if (team == null || hook.PickedFurni.Count == 0) {
            return;
        }

        foreach (var member in team.Members) {
            actions.Teleport(member, hook.PickedFurni[Random.Shared.Next(hook.PickedFurni.Count)].Id);
        }
    }
}
