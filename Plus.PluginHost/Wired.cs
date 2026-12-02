using System.Reflection;
using Plus.Plugin;
using Plus.Plugin.Protocol;

namespace Plus.PluginHost;

/// <summary>The Wired boxes of one plugin: the classes with a box attribute, what the emulator needs to know of them, and their answers.</summary>
internal sealed class WiredBoxes
{
    private readonly List<Box> _boxes;
    private readonly IReadOnlyDictionary<Type, string> _triggers;

    private WiredBoxes(List<Box> boxes)
    {
        _boxes = boxes;
        _triggers = boxes.Where(box => box.Kind == WiredBoxKind.Trigger).ToDictionary(box => box.Class, box => box.Name);
    }

    public bool Any => _boxes.Count > 0;

    public IEnumerable<Type> Classes => _boxes.Select(box => box.Class);

    /// <summary>The names of the plugin's triggers by class, so an answer can fire them.</summary>
    public IReadOnlyDictionary<Type, string> Triggers => _triggers;

    /// <summary>The name of a trigger class of this plugin, or null for a class that is no trigger of it.</summary>
    public string? TriggerName(Type type) => _triggers.GetValueOrDefault(type);

    /// <summary>Finds the box classes of a plugin. A class whose attribute does not fit its interface is left out with a warning.</summary>
    public static WiredBoxes Find(IEnumerable<Type> types, Action<string> warn)
    {
        var boxes = new List<Box>();

        foreach (var type in types.Where(type => type is { IsAbstract: false, IsClass: true })) {
            Box? box = null;

            if (type.GetCustomAttribute<WiredEffectAttribute>() is { } effect) {
                box = Check<IWiredEffect>(type, new(type, WiredBoxKind.Effect, effect.Name, effect.Needs, effect.Else, -1), warn);
            }
            else if (type.GetCustomAttribute<WiredConditionAttribute>() is { } condition) {
                box = Check<IWiredCondition>(type, new(type, WiredBoxKind.Condition, condition.Name, condition.Needs, false, -1), warn);
            }
            else if (type.GetCustomAttribute<WiredTriggerAttribute>() is { } trigger) {
                box = Check<IWiredTrigger>(type, new(type, WiredBoxKind.Trigger, trigger.Name, HookContext.None, false, trigger.MatchSlot), warn);
            }

            if (box != null) {
                boxes.Add(box);
            }
        }

        return new(boxes);
    }

    /// <summary>What the emulator needs to know of each box. The number of a box is its place in this list.</summary>
    public WiredBoxSpec[] Specs(IServiceProvider services, Action<string> warn)
    {
        var specs = new List<WiredBoxSpec>();

        for (var i = 0; i < _boxes.Count; i++) {
            var box = _boxes[i];

            try {
                var editor = ((IWiredBox)services.GetService(box.Class)!).Editor;
                var (way, name, fields) = editor switch
                {
                    ExistingEditor existing => (WiredEditorWay.Existing, existing.BuiltInBox, (IReadOnlyList<WiredField>)[]),
                    ClientEditor client => (WiredEditorWay.Client, client.Component, client.Fields),
                    FormEditor form => (WiredEditorWay.Form, "", form.Fields),
                    _ => (WiredEditorWay.Form, "", []),
                };

                specs.Add(new(box.Name, box.Kind, (ushort)i, (int)box.Needs, box.Else, box.MatchSlot, way, name ?? "", [.. (fields ?? []).Select(Spec)]));
            }
            catch (Exception e) {
                warn($"The Wired box '{box.Name}' was not added, because its editor could not be read: {e.Message}");
            }
        }

        return [.. specs];
    }

    /// <summary>Runs a box on a hook thread. An exception goes to the caller, which answers "failed": an effect does nothing, a condition is skipped.</summary>
    public (HookStatus Status, byte[] Body) Answer(IServiceProvider services, PluginHookType type, ushort handler, byte[] body)
    {
        if (handler >= _boxes.Count) {
            return (HookStatus.Unknown, []);
        }

        var box = _boxes[handler];
        var request = WireCodec.Decode<WiredHookRequest>(body);
        var instance = services.GetService(box.Class);

        switch (type) {
            case PluginHookType.WiredEffect when box.Kind == WiredBoxKind.Effect && instance is IWiredEffect effect:
                var actions = new HostRoomActions(_triggers);

                // An effect whose avatar source gives several avatars runs once per avatar, each time with that avatar as the actor.
                if (request.Actors.Length == 0) {
                    effect.Run(Hook(request, null), actions);
                }

                foreach (var actor in request.Actors) {
                    effect.Run(Hook(request, actor), actions);
                }

                return (HookStatus.Answered, WireCodec.Encode(new WiredHookAnswer([], [.. actions.List])));
            case PluginHookType.WiredCondition when box.Kind == WiredBoxKind.Condition && instance is IWiredCondition condition:
                // A condition asked about several avatars is checked once per avatar, each time with that avatar as the actor.
                byte[] passes = request.Actors.Length == 0
                    ? [condition.Check(Hook(request, null)) ? (byte)1 : (byte)0]
                    : [.. request.Actors.Select(actor => condition.Check(Hook(request, actor)) ? (byte)1 : (byte)0)];

                return (HookStatus.Answered, WireCodec.Encode(new WiredHookAnswer(passes, [])));
            default:
                return (HookStatus.Unknown, []);
        }
    }

    private static Box? Check<TContract>(Type type, Box box, Action<string> warn)
    {
        if (typeof(TContract).IsAssignableFrom(type)) {
            return box;
        }

        warn($"{type.Name} has a Wired attribute but does not implement {typeof(TContract).Name}. It is not added.");

        return null;
    }

    private static WiredFieldSpec Spec(WiredField field) => field switch
    {
        NumberField number => new(WiredFieldKind.Number, number.Label, number.Slot, number.Min, number.Max, number.Default, []),
        CheckField check => new(WiredFieldKind.Check, check.Label, check.Slot, 0, 1, check.Default ? 1 : 0, []),
        ChoiceField choice => new(WiredFieldKind.Choice, choice.Label, choice.Slot, 0, choice.Options.Count - 1, choice.Default, [.. choice.Options]),
        TeamField team => new(WiredFieldKind.Team, team.Label, team.Slot, (int)GameTeam.Red, (int)GameTeam.Yellow, (int)GameTeam.Red, []),
        TextField text => new(WiredFieldKind.Text, text.Label, -1, 0, text.MaxLength, 0, []),
        FurniPickerField picker => new(WiredFieldKind.FurniPicker, picker.Label, -1, 0, picker.Max, 0, []),
        AvatarSourceField source => new(WiredFieldKind.AvatarSource, source.Label, -1, 0, 0, 0, []),
        FurniSourceField source => new(WiredFieldKind.FurniSource, source.Label, -1, 0, 0, 0, []),
        DelayField delay => new(WiredFieldKind.Delay, delay.Label, -1, 0, 0, 0, []),
        _ => throw new InvalidOperationException($"The field {field.GetType().Name} is not known to this plugin process."),
    };

    private static WiredHook Hook(in WiredHookRequest request, WiredAvatar? actor) => new(
        new(request.RoomId),
        new([.. request.Numbers], request.Text, [.. request.FurniIds.Select(id => new FurniId(id))], TimeSpan.FromMilliseconds(request.DelayMs)),
        new(request.EventKind, request.EventText, Team(request.EventTeam), request.EventValue, request.PluginTrigger, request.Key),
        actor is { } avatar ? Avatar(avatar) : null,
        request.EventFurni.Length > 0 ? Furni(request.EventFurni[0]) : null,
        [.. request.SelectedAvatars.Select(id => new AvatarId(id))],
        [.. request.SelectedFurni.Select(id => new FurniId(id))],
        [.. request.Picked.Select(Furni)],
        [.. request.Avatars.Select(Avatar)],
        request.GameRunning,
        [.. request.Teams.Select(team => new TeamInfo(Team(team.Team), team.Score, [.. team.Members.Select(id => new AvatarId(id))]))]);

    internal static AvatarInfo Avatar(WiredAvatar avatar) => new(new(avatar.Id), avatar.PlayerId > 0 ? new PlayerId(avatar.PlayerId) : null, avatar.Name,
        new(avatar.X, avatar.Y), avatar.Z, avatar.Rotation, Team(avatar.Team), avatar.Effect, avatar.HandItem, avatar.IsBot);

    internal static FurniInfo Furni(FurniSnapshot furni) => new(new(furni.Id), furni.DefinitionId, furni.ItemName, furni.InteractionName,
        new(furni.X, furni.Y), furni.Width, furni.Length, furni.Height, furni.Rotation, furni.State, new(furni.OwnerId));

    internal static GameTeam Team(byte team) => team is >= (byte)GameTeam.Red and <= (byte)GameTeam.Yellow ? (GameTeam)team : GameTeam.None;

    private sealed record Box(Type Class, WiredBoxKind Kind, string Name, HookContext Needs, bool Else, int MatchSlot);
}

/// <summary>Collects the actions of one answer. The emulator checks each one and applies none of a list that is too long.</summary>
internal sealed class HostRoomActions(IReadOnlyDictionary<Type, string> triggers) : RoomActions
{
    public List<WiredAction> List { get; } = [];

    public override void Teleport(AvatarId avatar, FurniId toFurniId, bool fast = false) => Add(WiredActionKind.Teleport, avatar.Value, toFurniId.Value, number: fast ? 1 : 0);

    public override void MoveAvatar(AvatarId avatar, Tile to) => Add(WiredActionKind.MoveAvatar, avatar.Value, x: to.X, y: to.Y);

    public override void SetState(FurniId furniId, string state) => Add(WiredActionKind.SetState, furni: furniId.Value, text: state);

    public override void MoveFurni(FurniId furniId, Tile to, int? rotation = null) => Add(WiredActionKind.MoveFurni, furni: furniId.Value, x: to.X, y: to.Y, number: rotation ?? -1);

    public override void Effect(AvatarId avatar, int effectId) => Add(WiredActionKind.Effect, avatar.Value, number: effectId);

    public override void HandItem(AvatarId avatar, int handItemId) => Add(WiredActionKind.HandItem, avatar.Value, number: handItemId);

    public override void Whisper(AvatarId avatar, string text) => Add(WiredActionKind.Whisper, avatar.Value, text: text);

    public override void Say(AvatarId avatar, string text) => Add(WiredActionKind.Say, avatar.Value, text: text);

    public override void Alert(AvatarId avatar, string text) => Add(WiredActionKind.Alert, avatar.Value, text: text);

    public override void JoinTeam(AvatarId avatar, GameTeam team) => Add(WiredActionKind.JoinTeam, avatar.Value, number: (int)team);

    public override void LeaveTeam(AvatarId avatar) => Add(WiredActionKind.LeaveTeam, avatar.Value);

    public override void AddScore(GameTeam team, int points) => Add(WiredActionKind.AddScore, x: (int)team, number: points);

    public override void FireTrigger<TTrigger>(AvatarId? avatar = null, FurniId? furniId = null, int key = 0)
    {
        if (!triggers.TryGetValue(typeof(TTrigger), out var name)) {
            throw new InvalidOperationException($"{typeof(TTrigger).Name} is no Wired trigger of this plugin. A plugin fires only its own triggers.");
        }

        Add(WiredActionKind.FireTrigger, avatar?.Value ?? 0, furniId?.Value ?? 0, number: key, text: name);
    }

    public override void Collision(AvatarId avatar, FurniId furniId) => Add(WiredActionKind.Collision, avatar.Value, furniId.Value);

    private void Add(WiredActionKind kind, int avatar = 0, int furni = 0, int x = 0, int y = 0, int number = 0, string text = "")
    {
        if (List.Count >= WiredLimits.MostActions) {
            throw new InvalidOperationException($"An answer has at most {WiredLimits.MostActions} actions.");
        }

        List.Add(new(kind, avatar, furni, x, y, number, text ?? ""));
    }
}
