using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Plus.Plugin.Testing;

// Furni interactions, balls, furniture rows and Wired triggers of the plugin, with the checks of the emulator.
public sealed partial class FakeHotel
{
    private const int LongestPublicName = 56;
    private const int LargestSide = 32;
    private const int MostStates = 32;
    private const int LongestState = 64;
    private const HookContext AllContext = (HookContext)255;

    private static readonly string[] HotelBoxPrefixes = ["wf_act_", "wf_cnd_", "wf_trg_", "wf_slc_", "wf_xtra_", "wf_var_", "wired_"];

    // Toggle State never changes these furni, whatever states they have.
    private static readonly HashSet<string> ToggleLeavesAlone = new(StringComparer.OrdinalIgnoreCase)
    {
        "wf_floor_switch1", "wf_floor_switch2", "wf_antenna1", "wf_antenna2", "wf_pressureplate", "wf_arrowplate", "wf_arrowplate_8dir",
        "wf_ringplate", "wf_box", "wf_pyramid", "wf_tile1", "wf_tile2",
    };

    private static readonly HashSet<string> Steps =
        [nameof(IFurniInteraction.OnUse), nameof(IFurniInteraction.OnWalkOn), nameof(IFurniInteraction.OnWalkOff), nameof(IFurniInteraction.OnPlace), nameof(IFurniInteraction.OnMove)];

    private readonly Dictionary<string, (Type Class, HashSet<string> Steps)> _interactions = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(Type Class, string Name)> _balls = [];
    private readonly List<FurnitureRow> _rows = [];
    private readonly Dictionary<Type, string> _triggers = [];
    private readonly List<WiredBox> _boxes = [];
    private readonly Dictionary<Type, WiredBox> _registered = [];

    // The names of the interactions, balls and Wired boxes that the emulator took. A furniture row must name one of them.
    private readonly HashSet<string> _owned = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The rooms and furniture definitions that plugin code reads through <see cref="IRooms"/> and <see cref="IFurniDirectory"/>.</summary>
    public FakeRooms Rooms { get; }

    /// <summary>The numbers of the plugin's balls that the emulator accepts, by ball name, as the ball classes give them now.</summary>
    public IReadOnlyDictionary<string, BallParameters> Balls => _balls
        .Select(ball => (ball.Name, Numbers: Numbers(ball.Class, out _)))
        .Where(ball => ball.Numbers != null)
        .ToDictionary(ball => ball.Name, ball => ball.Numbers!);

    /// <summary>The furniture rows of the plugin that the emulator accepts.</summary>
    public IReadOnlyList<FurnitureRow> FurnitureRows => _rows;

    /// <summary>A new list for the actions of a Wired effect that a test runs itself.</summary>
    public ActionRecorder NewActions() => Recorder(wired: true, []);

    /// <summary>
    /// Runs the use step of the plugin furni with the interaction name of <see cref="FurniUse.Furni"/>, as on a hook thread.
    /// Returns the actions, or null when the emulator would not ask the plugin: no interaction has that name, or its class does not implement the step.
    /// </summary>
    public Task<IReadOnlyList<RoomAction>?> UseInteractionAsync(FurniUse use) => InteractAsync(use.Furni, nameof(IFurniInteraction.OnUse), (furni, actions) => furni.OnUse(use, actions));

    public Task<IReadOnlyList<RoomAction>?> WalkOnInteractionAsync(FurniStep step) =>
        InteractAsync(step.Furni, nameof(IFurniInteraction.OnWalkOn), (furni, actions) => furni.OnWalkOn(step, actions));

    public Task<IReadOnlyList<RoomAction>?> WalkOffInteractionAsync(FurniStep step) =>
        InteractAsync(step.Furni, nameof(IFurniInteraction.OnWalkOff), (furni, actions) => furni.OnWalkOff(step, actions));

    public Task<IReadOnlyList<RoomAction>?> PlaceInteractionAsync(FurniPlacement placement) =>
        InteractAsync(placement.Furni, nameof(IFurniInteraction.OnPlace), (furni, actions) => furni.OnPlace(placement, actions));

    public Task<IReadOnlyList<RoomAction>?> MoveInteractionAsync(FurniMove move) =>
        InteractAsync(move.Furni, nameof(IFurniInteraction.OnMove), (furni, actions) => furni.OnMove(move, actions));

    /// <summary>
    /// Runs a Wired effect of the plugin as the plugin process does, as on a hook thread. With avatars, as from an avatar source, the effect runs once
    /// for each avatar, with that avatar as <see cref="WiredHook.Actor"/>. Without avatars it runs once with the hook as it is.
    /// Returns all actions of the answer, or null when the emulator took no such box. An effect that throws answers no actions.
    /// </summary>
    public async Task<IReadOnlyList<RoomAction>?> RunEffectAsync<TEffect>(WiredHook hook, params AvatarInfo[] avatars) where TEffect : IWiredEffect
    {
        RequireRunning();

        if (!_registered.TryGetValue(typeof(TEffect), out var box)) {
            return null;
        }

        var actions = Recorder(wired: true, [.. hook.PickedFurni ?? [], .. hook.EventFurni is { } eventFurni ? [eventFurni] : Array.Empty<FurniInfo>()]);
        IReadOnlyList<RoomAction> answer = [];
        _answering = true;

        try {
            var effect = (IWiredEffect)Services.GetRequiredService(box.Class);

            if (avatars.Length == 0) {
                effect.Run(hook, actions);
            }

            foreach (var avatar in avatars) {
                effect.Run(hook with { Actor = avatar }, actions);
            }

            answer = actions.Actions;
        }
        catch (Exception e) {
            Fail($"Wired effect {box.Name}", e);
        }
        finally {
            _answering = false;
        }

        await StepAsync();

        return answer;
    }

    internal string? TriggerName(Type trigger) => _triggers.GetValueOrDefault(trigger);

    /// <summary>True for a Wired box of this plugin that the emulator took, or a Wired box of the hotel. The fake does not know the boxes of other plugins.</summary>
    internal bool IsWiredBox(string interactionName) =>
        _registered.Values.Any(box => string.Equals(box.Name, interactionName, StringComparison.OrdinalIgnoreCase))
        || HotelBoxPrefixes.Any(prefix => interactionName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

    private void Dropped(string message) => AddLog(PluginLogLevel.Warning, message);

    private ActionRecorder Recorder(bool wired, IReadOnlyList<FurniInfo> given) => new(_triggers, wired, Dropped, (id, state) => StateRefusal(id, state, given));

    /// <summary>
    /// Why the emulator would not write this state into the furni, or null. A furni of an interaction of this plugin takes any text. Any other furni takes
    /// only a plain number state, and only when its own state is a plain number or empty. A furni that the fake does not know is not checked,
    /// and neither is the number of states of a furni.
    /// </summary>
    private string? StateRefusal(FurniId id, string state, IReadOnlyList<FurniInfo> given)
    {
        if ((given.FirstOrDefault(furni => furni.Id == id) ?? Rooms.All.SelectMany(room => room.Furni).FirstOrDefault(furni => furni.Id == id)) is not { } target
            || _interactions.ContainsKey(target.InteractionName)) {
            return null;
        }

        if (IsWiredBox(target.InteractionName)) {
            return "A Wired box takes no state from a plugin.";
        }

        return ToggleLeavesAlone.Contains(target.ItemName) || !IsNumberState(state) || (target.State ?? "").Length > 0 && !IsNumberState(target.State!)
            ? "A furni that is not of an interaction of this plugin takes only a number state that it has, as Toggle State gives it."
            : null;
    }

    private static bool IsNumberState(string state) => int.TryParse(state, NumberStyles.None, CultureInfo.InvariantCulture, out _);

    /// <summary>A step that fails changes nothing, as in the emulator. Its error is a failure of the plugin.</summary>
    private async Task<IReadOnlyList<RoomAction>?> InteractAsync(FurniInfo furni, string step, Action<IFurniInteraction, RoomActions> run)
    {
        RequireRunning();

        if (!_interactions.TryGetValue(furni.InteractionName, out var interaction) || !interaction.Steps.Contains(step)) {
            return null;
        }

        var actions = Recorder(wired: false, [furni]);
        IReadOnlyList<RoomAction> answer = [];
        _answering = true;

        try {
            run((IFurniInteraction)Services.GetRequiredService(interaction.Class), actions);
            answer = actions.Actions;
        }
        catch (Exception e) {
            Fail($"furni interaction {furni.InteractionName}", e);
        }
        finally {
            _answering = false;
        }

        await StepAsync();

        return answer;
    }

    /// <summary>Finds the Wired boxes, furni interactions and balls before the plugin's container is built.</summary>
    private void FindFurni(Type[] types)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var type in types) {
            if (WiredBox.Of(type, message => AddLog(PluginLogLevel.Warning, message)) is { } box) {
                _boxes.Add(box);

                if (box.Kind == WiredBoxKind.Trigger && NameRefusal(box.Name) == null) {
                    _triggers[type] = box.Name;
                }
            }

            if (type.GetCustomAttribute<FurniInteractionAttribute>() is { } interaction && typeof(IFurniInteraction).IsAssignableFrom(type)) {
                var steps = Implemented(type);
                var refusal = Named(interaction.Name, names)
                              ?? (steps.Count == 0 ? "An interaction implements at least one step, and only the known steps." : null)
                              ?? ((interaction.Needs & ~AllContext) != 0 ? "The interaction asks for a part of the room that is not known." : null);

                if (Accept("furni interaction", interaction.Name, refusal, type)) {
                    _interactions[interaction.Name] = (type, steps);
                    _owned.Add(interaction.Name);
                }
            }
            else if (type.GetCustomAttribute<FurniBallAttribute>() is { } ball && typeof(IFurniBall).IsAssignableFrom(type)) {
                if (Accept("ball", ball.Name, Named(ball.Name, names), type)) {
                    _balls.Add((type, ball.Name));
                    _owned.Add(ball.Name);
                }
            }
            else if (type.GetCustomAttribute<FurniInteractionAttribute>() != null) {
                AddLog(PluginLogLevel.Warning, $"{type.Name} has [FurniInteraction] but does not implement {nameof(IFurniInteraction)}. It is not added.");
            }
            else if (type.GetCustomAttribute<FurniBallAttribute>() != null) {
                AddLog(PluginLogLevel.Warning, $"{type.Name} has [FurniBall] but does not implement {nameof(IFurniBall)}. It is not added.");
            }
        }
    }

    /// <summary>Registers the Wired boxes with the editors that their classes give, then adds the furniture rows, as the plugin process does at the start.</summary>
    private void AddBoxesAndRows(Type[] types)
    {
        foreach (var box in _boxes) {
            string? refusal;

            try {
                var editor = ((IWiredBox)Services.GetRequiredService(box.Class)).Editor;
                WiredBoxRules.CheckFields(editor);
                refusal = NameRefusal(box.Name) ?? WiredBoxRules.Refusal(box, editor);
            }
            catch (Exception e) {
                AddLog(PluginLogLevel.Warning, $"The Wired box '{box.Name}' was not added, because its editor could not be read: {e.Message}");

                continue;
            }

            if (refusal != null) {
                AddLog(PluginLogLevel.Warning, $"The Wired box '{box.Name}' was not added: {refusal}");

                continue;
            }

            _owned.Add(box.Name);
            _registered[box.Class] = box;
        }

        foreach (var type in types) {
            if (type.GetCustomAttribute<FurniDefinitionAttribute>() is not { } row) {
                continue;
            }

            if (FurniName(type) is not { } interactionName) {
                AddLog(PluginLogLevel.Warning, $"The furniture row '{row.Name}' of {type.Name} was not added, because its class has no Wired box, furni interaction or ball.");

                continue;
            }

            var refusal = NameRefusal(row.Name)?.Replace("box name", "item name", StringComparison.Ordinal)
                          ?? (!_owned.Contains(interactionName) ? "The row names an interaction, a ball or a Wired box that this plugin did not register." : null)
                          ?? ((row.PublicName ?? "").Length > LongestPublicName ? $"A public name has at most {LongestPublicName} characters." : null)
                          ?? (row.Width is < 1 or > LargestSide || row.Length is < 1 or > LargestSide ? $"A furni is 1 to {LargestSide} tiles wide and long." : null);

            if (refusal != null) {
                AddLog(PluginLogLevel.Warning, $"The furniture row '{row.Name}' was not added: {refusal}");

                continue;
            }

            _rows.Add(new(row.Name, interactionName, row.PublicName ?? "", row.Kind, row.Width, row.Length, row.CanWalk, row.CanSit, row.CanStack));
        }
    }

    private bool Accept(string what, string name, string? refusal, Type type)
    {
        if (refusal != null) {
            AddLog(PluginLogLevel.Warning, $"The {what} '{name}' was not added: {refusal}");

            return false;
        }

        _services.TryAddSingleton(type);

        return true;
    }

    /// <summary>Checks the numbers of the balls when the plugin starts.</summary>
    private void CheckFurni() => CheckBalls("ball");

    /// <summary>The plugin sends the numbers of its balls again after a setting changed. Numbers that the emulator refuses are not used.</summary>
    private void CheckBalls(string what)
    {
        foreach (var (type, name) in _balls) {
            if (Numbers(type, out var refusal) == null) {
                AddLog(PluginLogLevel.Warning, $"The {what} '{name}' was not added: {refusal}");
            }
        }
    }

    private BallParameters? Numbers(Type type, out string refusal)
    {
        BallParameters numbers;

        try {
            numbers = ((IFurniBall)Services.GetRequiredService(type)).Parameters;
        }
        catch (Exception e) {
            refusal = $"its numbers could not be read: {e.Message}";

            return null;
        }

        refusal = BallRefusal(numbers with { States = numbers.States ?? [] }) ?? "";

        return refusal.Length > 0 ? null : numbers with { States = [.. numbers.States ?? []] };
    }

    private static string? BallRefusal(BallParameters ball)
    {
        if (ball.KickPower is < 1 or > 20 || ball.DribblePower is < 1 or > 20) {
            return "A ball has a kick power and a dribble power from 1 to 20.";
        }

        if (ball.StepMilliseconds is < 60 or > 2000) {
            return "A ball waits from 60 to 2000 milliseconds between two moves.";
        }

        if (ball.States!.Count > MostStates || ball.States.Any(state => state.Length > LongestState)) {
            return $"A ball has at most {MostStates} states of at most {LongestState} characters.";
        }

        if (ball.AvatarPass is < 0 or > 100 || ball.AvatarStop is < 0 or > 100 || ball.AvatarBounce is < 0 or > 100
            || ball.AvatarPass + ball.AvatarStop + ball.AvatarBounce == 0) {
            return "The weights at an avatar are from 0 to 100, and at least one is above 0.";
        }

        if (ball.MaxTurns is < 1 or > 8) {
            return "A ball turns around 1 to 8 times in one move.";
        }

        return ball.GoalFlashMilliseconds is < 0 or > 10_000 ? "A goal flashes for 0 to 10000 milliseconds." : null;
    }

    private string? Named(string name, HashSet<string> names) =>
        NameRefusal(name)?.Replace("A box name", "A name", StringComparison.Ordinal) ?? (!names.Add(name) ? "The plugin registers this name twice." : null);

    /// <summary>The rule of the emulator for the names of Wired boxes, furni interactions, balls and furniture rows.</summary>
    private string? NameRefusal(string name)
    {
        if (!FurniNameRule().IsMatch(name ?? "")) {
            return "A box name has 1 to 64 lower-case letters, digits and underscores.";
        }

        return name!.Length <= Plugin.Id.Length + 1 || !name.StartsWith(Plugin.Id + "_", StringComparison.Ordinal)
            ? $"A box name starts with the plugin id and an underscore: '{Plugin.Id}_'."
            : null;
    }

    /// <summary>The steps that the class implements itself. A step that only the empty default of the interface has is not asked for.</summary>
    private static HashSet<string> Implemented(Type type)
    {
        var map = type.GetInterfaceMap(typeof(IFurniInteraction));
        var steps = new HashSet<string>();

        for (var i = 0; i < map.InterfaceMethods.Length; i++) {
            if (map.TargetMethods[i].DeclaringType != typeof(IFurniInteraction) && Steps.Contains(map.InterfaceMethods[i].Name)) {
                steps.Add(map.InterfaceMethods[i].Name);
            }
        }

        return steps;
    }

    private static string? WiredName(Type type) =>
        type.GetCustomAttribute<WiredEffectAttribute>()?.Name ?? type.GetCustomAttribute<WiredConditionAttribute>()?.Name ?? type.GetCustomAttribute<WiredTriggerAttribute>()?.Name;

    /// <summary>The interaction, ball or Wired box name on the class, which a furniture row on the same class gets.</summary>
    private static string? FurniName(Type type) => type switch
    {
        _ when type.GetCustomAttribute<FurniInteractionAttribute>() is { } interaction => typeof(IFurniInteraction).IsAssignableFrom(type) ? interaction.Name : null,
        _ when type.GetCustomAttribute<FurniBallAttribute>() is { } ball => typeof(IFurniBall).IsAssignableFrom(type) ? ball.Name : null,
        _ => WiredName(type),
    };

    [GeneratedRegex(@"^[a-z0-9_]{1,64}\z")]
    private static partial Regex FurniNameRule();
}
