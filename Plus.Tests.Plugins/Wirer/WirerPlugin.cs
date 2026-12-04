using System.Globalization;
using Plus.Plugin;

namespace Plus.Tests.Plugins.Wirer;

/// <summary>Wired boxes for the tests: effects that act on the actor, a condition that answers as it is told, and a trigger it fires.</summary>
public sealed class WirerPlugin : PluginBase;

/// <summary>Moves the actor to the tile in slots 0 and 1.</summary>
[WiredEffect("wirer_move", Needs = HookContext.Actor)]
public sealed class Move : IWiredEffect
{
    public WiredEditor Editor => WiredEditor.Form(new NumberField("X", 0, 0, 63, 0), new NumberField("Y", 1, 0, 63, 0), new DelayField("Delay"));

    public void Run(WiredHook hook, RoomActions actions)
    {
        if (hook.Actor is { } actor) {
            actions.MoveAvatar(actor.Id, new(hook.Settings.Number(0), hook.Settings.Number(1)));
        }
    }
}

/// <summary>Moves the actor like <see cref="Move"/>, when the conditions of the stack fail.</summary>
[WiredEffect("wirer_move_else", Needs = HookContext.Actor, Else = true)]
public sealed class MoveElse : IWiredEffect
{
    public WiredEditor Editor => WiredEditor.Form(new NumberField("X", 0, 0, 63, 0), new NumberField("Y", 1, 0, 63, 0));

    public void Run(WiredHook hook, RoomActions actions) => new Move().Run(hook, actions);
}

/// <summary>Answers by the mode in slot 0: 0 fails, 1 passes, 2 throws, 3 answers after the time limit.</summary>
[WiredCondition("wirer_check", Needs = HookContext.Actor)]
public sealed class Checker : IWiredCondition
{
    public WiredEditor Editor => WiredEditor.Form(new ChoiceField("Mode", 0, ["fail", "pass", "throw", "sleep"], 1));

    public bool Check(WiredHook hook)
    {
        switch (hook.Settings.Number(0)) {
            case 2:
                throw new InvalidOperationException("The test asked this condition to fail.");
            case 3:
                Thread.Sleep(3000);

                return true;
            default:
                return hook.Settings.Number(0) == 1 && hook.Actor != null;
        }
    }
}

/// <summary>A trigger that the plugin fires. The key must equal slot 0.</summary>
[WiredTrigger("wirer_ping", MatchSlot = 0)]
public sealed class Ping : IWiredTrigger
{
    public WiredEditor Editor => WiredEditor.Form(new NumberField("Key", 0, 0, 100, 0));
}

/// <summary>Fires <see cref="Ping"/> for the actor with the key in slot 0.</summary>
[WiredEffect("wirer_fire", Needs = HookContext.Actor)]
public sealed class Fire : IWiredEffect
{
    public WiredEditor Editor => WiredEditor.Form(new NumberField("Key", 0, 0, 100, 0));

    public void Run(WiredHook hook, RoomActions actions)
    {
        if (hook.Actor is { } actor) {
            actions.FireTrigger<Ping>(actor.Id, key: hook.Settings.Number(0));
        }
    }
}

/// <summary>Writes what the hook brought into the state of the first picked furni, so a test can read it.</summary>
[WiredEffect("wirer_tell", Needs = HookContext.Actor | HookContext.PickedFurni | HookContext.Teams | HookContext.RoomAvatars)]
public sealed class Tell : IWiredEffect
{
    public WiredEditor Editor => WiredEditor.Form(new FurniPickerField("Furni", 5), new TextField("Note", 20), new TeamField("Team", 0));

    public void Run(WiredHook hook, RoomActions actions)
    {
        if (hook.PickedFurni.Count == 0) {
            return;
        }

        var team = hook.Teams.FirstOrDefault(info => info.Team == hook.Settings.Team(0));
        var text = string.Create(CultureInfo.InvariantCulture,
            $"{hook.Actor?.Name}|{hook.Settings.Text}|{hook.PickedFurni.Count}|{hook.Avatars.Count}|{team?.Members.Count ?? -1}");
        actions.SetState(hook.PickedFurni[0].Id, text);
    }
}

/// <summary>Uses the editor of the hotel's own teleport box.</summary>
[WiredEffect("wirer_borrowed")]
public sealed class Borrowed : IWiredEffect
{
    public WiredEditor Editor => WiredEditor.Existing("wf_act_teleport_to");

    public void Run(WiredHook hook, RoomActions actions) { }
}

/// <summary>Uses an editor of the plugin's client part.</summary>
[WiredCondition("wirer_client")]
public sealed class ClientDrawn : IWiredCondition
{
    public WiredEditor Editor => WiredEditor.Client("wirer.check", new CheckField("On", 0, true));

    public bool Check(WiredHook hook) => hook.Settings.Number(0) == 1;
}

/// <summary>A name of another plugin. The emulator refuses it.</summary>
[WiredEffect("other_box")]
public sealed class Foreign : IWiredEffect
{
    public void Run(WiredHook hook, RoomActions actions) { }
}
