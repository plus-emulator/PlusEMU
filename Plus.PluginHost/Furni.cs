using System.Reflection;
using Plus.Plugin;
using Plus.Plugin.Protocol;

namespace Plus.PluginHost;

/// <summary>
/// The furni of one plugin: the classes with a furni interaction, the balls and the furniture rows, what the emulator needs to know of them,
/// and the answers of the interactions.
/// </summary>
internal sealed class FurniClasses
{
    private static readonly IReadOnlyDictionary<string, FurniHookStep> Steps = new Dictionary<string, FurniHookStep>
    {
        [nameof(IFurniInteraction.OnUse)] = FurniHookStep.Use,
        [nameof(IFurniInteraction.OnWalkOn)] = FurniHookStep.WalkOn,
        [nameof(IFurniInteraction.OnWalkOff)] = FurniHookStep.WalkOff,
        [nameof(IFurniInteraction.OnPlace)] = FurniHookStep.Place,
        [nameof(IFurniInteraction.OnMove)] = FurniHookStep.Move,
    };

    private readonly List<Interaction> _interactions;
    private readonly List<(Type Class, string Name)> _balls;
    private readonly List<FurniRowSpec> _rows;

    private FurniClasses(List<Interaction> interactions, List<(Type Class, string Name)> balls, List<FurniRowSpec> rows)
    {
        _interactions = interactions;
        _balls = balls;
        _rows = rows;
    }

    public bool Any => _interactions.Count > 0 || _balls.Count > 0 || _rows.Count > 0;

    public bool HasBalls => _balls.Count > 0;

    public IEnumerable<Type> Classes => _interactions.Select(interaction => interaction.Class).Concat(_balls.Select(ball => ball.Class));

    /// <summary>Finds the furni classes of a plugin. A class whose attribute does not fit its interface is left out with a warning.</summary>
    public static FurniClasses Find(IEnumerable<Type> types, Action<string> warn)
    {
        var interactions = new List<Interaction>();
        var balls = new List<(Type, string)>();
        var rows = new List<FurniRowSpec>();

        foreach (var type in types.Where(type => type is { IsAbstract: false, IsClass: true })) {
            var named = Name(type);

            if (type.GetCustomAttribute<FurniInteractionAttribute>() is { } interaction) {
                if (typeof(IFurniInteraction).IsAssignableFrom(type)) {
                    interactions.Add(new(type, interaction.Name, interaction.Needs, Implemented(type)));
                }
                else {
                    warn($"{type.Name} has [FurniInteraction] but does not implement {nameof(IFurniInteraction)}. It is not added.");
                    named = null;
                }
            }
            else if (type.GetCustomAttribute<FurniBallAttribute>() is { } ball) {
                if (typeof(IFurniBall).IsAssignableFrom(type)) {
                    balls.Add((type, ball.Name));
                }
                else {
                    warn($"{type.Name} has [FurniBall] but does not implement {nameof(IFurniBall)}. It is not added.");
                    named = null;
                }
            }

            if (type.GetCustomAttribute<FurniDefinitionAttribute>() is not { } row) {
                continue;
            }

            if (named == null) {
                warn($"The furniture row '{row.Name}' of {type.Name} was not added, because its class has no Wired box, furni interaction or ball.");

                continue;
            }

            rows.Add(new(row.Name, named, row.PublicName ?? "", row.Kind == FurniKind.Wall ? (byte)1 : (byte)0, row.Width, row.Length, row.CanWalk, row.CanSit, row.CanStack));
        }

        return new(interactions, balls, rows);
    }

    /// <summary>What the emulator needs to know. The number of an interaction is its place in the list.</summary>
    public FurniRegistration Registration(IServiceProvider services, Action<string> warn) =>
        new([.. _interactions.Select((interaction, handler) => new FurniInteractionSpec(interaction.Name, (ushort)handler, (int)interaction.Needs, interaction.Steps))],
            Balls(services, warn), [.. _rows]);

    /// <summary>The numbers of each ball as the ball class gives them now. A ball whose numbers cannot be read is left out with a warning.</summary>
    public BallSpec[] Balls(IServiceProvider services, Action<string> warn)
    {
        var specs = new List<BallSpec>();

        foreach (var (type, name) in _balls) {
            try {
                var numbers = ((IFurniBall)services.GetService(type)!).Parameters;
                specs.Add(new(name, numbers.KickPower, numbers.DribblePower, numbers.StepMilliseconds, [.. numbers.States ?? []], numbers.AvatarPass, numbers.AvatarStop,
                    numbers.AvatarBounce, numbers.MaxTurns, numbers.GoalFlashMilliseconds));
            }
            catch (Exception e) {
                warn($"The ball '{name}' was not added, because its numbers could not be read: {e.Message}");
            }
        }

        return [.. specs];
    }

    /// <summary>Runs a step of an interaction on a hook thread. An exception goes to the caller, which answers "failed": nothing changes.</summary>
    public (HookStatus Status, byte[] Body) Answer(IServiceProvider services, IReadOnlyDictionary<Type, string> triggers, ushort handler, byte[] body)
    {
        if (handler >= _interactions.Count) {
            return (HookStatus.Unknown, []);
        }

        var request = WireCodec.Decode<FurniHookRequest>(body);

        if (services.GetService(_interactions[handler].Class) is not IFurniInteraction interaction) {
            return (HookStatus.Unknown, []);
        }

        var actions = new HostRoomActions(triggers);
        var room = new RoomId(request.RoomId);
        var furni = EventCodec.Info(request.Furni);
        var avatar = request.Avatar.Length > 0 ? WiredBoxes.Avatar(request.Avatar[0]) : null;
        var player = new PlayerId(request.PlayerId);

        switch (request.Step) {
            case FurniHookStep.Use when avatar != null:
                interaction.OnUse(new(room, furni, avatar, request.Request, request.HasRights), actions);
                break;
            case FurniHookStep.WalkOn when avatar != null:
                interaction.OnWalkOn(new(room, furni, avatar), actions);
                break;
            case FurniHookStep.WalkOff when avatar != null:
                interaction.OnWalkOff(new(room, furni, avatar), actions);
                break;
            case FurniHookStep.Place:
                interaction.OnPlace(new(room, furni, player), actions);
                break;
            case FurniHookStep.Move:
                interaction.OnMove(new(room, furni, new(request.FromX, request.FromY), request.FromRotation, player), actions);
                break;
            default:
                return (HookStatus.Unknown, []);
        }

        return (HookStatus.Answered, WireCodec.Encode(new WiredHookAnswer([], [.. actions.List])));
    }

    /// <summary>The interaction, ball or Wired box name on the class, which a furniture row on the same class gets.</summary>
    private static string? Name(Type type) =>
        type.GetCustomAttribute<FurniInteractionAttribute>()?.Name ?? type.GetCustomAttribute<FurniBallAttribute>()?.Name
        ?? type.GetCustomAttribute<WiredEffectAttribute>()?.Name ?? type.GetCustomAttribute<WiredConditionAttribute>()?.Name
        ?? type.GetCustomAttribute<WiredTriggerAttribute>()?.Name;

    /// <summary>The steps that the class implements itself. A step that only the interface's empty default has is not asked for.</summary>
    private static FurniHookStep Implemented(Type type)
    {
        var map = type.GetInterfaceMap(typeof(IFurniInteraction));
        var steps = FurniHookStep.None;

        for (var i = 0; i < map.InterfaceMethods.Length; i++) {
            if (map.TargetMethods[i].DeclaringType != typeof(IFurniInteraction) && Steps.TryGetValue(map.InterfaceMethods[i].Name, out var step)) {
                steps |= step;
            }
        }

        return steps;
    }

    private sealed record Interaction(Type Class, string Name, HookContext Needs, FurniHookStep Steps);
}
