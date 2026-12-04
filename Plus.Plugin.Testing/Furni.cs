namespace Plus.Plugin.Testing;

/// <summary>
/// One action that a Wired effect or a furni interaction asked for. Only the values of its kind are set.
/// <see cref="Kind"/> is the name of the method on <see cref="RoomActions"/>, such as <c>SetState</c>.
/// </summary>
/// <param name="Number">The effect, hand item, key, points, rotation, or 1 for a fast teleport.</param>
/// <param name="Text">The state, the message, or the name of a fired trigger.</param>
public sealed record RoomAction(string Kind, AvatarId? Avatar = null, FurniId? Furni = null, Tile? Tile = null, int? Number = null, string Text = "", GameTeam? Team = null);

/// <summary>
/// Keeps the actions of a Wired effect or a furni interaction, with the checks of the plugin process.
/// An action whose values the emulator drops is left out, and the log of the hotel says why.
/// </summary>
public sealed class ActionRecorder : RoomActions
{
    private const int MostActions = 256;
    private const int LargestEffectOrHandItem = 99_999;
    private const int LongestText = 400;
    private const int LongestState = 64;
    private const int MostPoints = 1000;

    private readonly IReadOnlyDictionary<Type, string> _triggers;
    private readonly bool _wired;
    private readonly Action<string> _dropped;
    private readonly Func<FurniId, string, string?> _stateRefusal;
    private readonly List<RoomAction> _actions = [];

    internal ActionRecorder(IReadOnlyDictionary<Type, string> triggers, bool wired, Action<string> dropped, Func<FurniId, string, string?> stateRefusal)
    {
        _triggers = triggers;
        _wired = wired;
        _dropped = dropped;
        _stateRefusal = stateRefusal;
    }

    public IReadOnlyList<RoomAction> Actions => _actions;

    public override void Teleport(AvatarId avatar, FurniId toFurniId, bool fast = false) => Add(new("Teleport", avatar, toFurniId, Number: fast ? 1 : 0));

    public override void MoveAvatar(AvatarId avatar, Tile to) => Add(new("MoveAvatar", avatar, Tile: to));

    public override void SetState(FurniId furniId, string state) => Add(new("SetState", Furni: furniId, Text: state ?? ""));

    public override void MoveFurni(FurniId furniId, Tile to, int? rotation = null) => Add(new("MoveFurni", Furni: furniId, Tile: to, Number: rotation));

    public override void Effect(AvatarId avatar, int effectId) => Add(new("Effect", avatar, Number: effectId));

    public override void HandItem(AvatarId avatar, int handItemId) => Add(new("HandItem", avatar, Number: handItemId));

    public override void Whisper(AvatarId avatar, string text) => Add(new("Whisper", avatar, Text: text ?? ""));

    public override void Say(AvatarId avatar, string text) => Add(new("Say", avatar, Text: text ?? ""));

    public override void Alert(AvatarId avatar, string text) => Add(new("Alert", avatar, Text: text ?? ""));

    public override void JoinTeam(AvatarId avatar, GameTeam team) => Add(new("JoinTeam", avatar, Team: team));

    public override void LeaveTeam(AvatarId avatar) => Add(new("LeaveTeam", avatar));

    public override void AddScore(GameTeam team, int points) => Add(new("AddScore", Number: points, Team: team));

    public override void FireTrigger<TTrigger>(AvatarId? avatar = null, FurniId? furniId = null, int key = 0)
    {
        if (!_triggers.TryGetValue(typeof(TTrigger), out var name)) {
            throw new InvalidOperationException($"{typeof(TTrigger).Name} is no Wired trigger of this plugin. A plugin fires only its own triggers.");
        }

        Add(new("FireTrigger", avatar, furniId, Number: key, Text: name));
    }

    public override void Collision(AvatarId avatar, FurniId furniId) => Add(new("Collision", avatar, furniId));

    private void Add(RoomAction action)
    {
        if (_actions.Count >= MostActions) {
            throw new InvalidOperationException($"An answer has at most {MostActions} actions.");
        }

        if ((Dropped(action) ?? (action is { Kind: "SetState", Furni: { } furni } ? _stateRefusal(furni, action.Text) : null)) is { } reason) {
            _dropped($"The emulator drops the action {action.Kind}: {reason}");

            return;
        }

        _actions.Add(action);
    }

    /// <summary>Why the emulator drops an action for its values, or null. A furni interaction cannot change teams or scores.</summary>
    private string? Dropped(RoomAction action) => action.Kind switch
    {
        "JoinTeam" or "LeaveTeam" or "AddScore" when !_wired => "A furni interaction cannot change teams or scores.",
        "SetState" when action.Text.Length > LongestState => $"A state has at most {LongestState} characters.",
        "MoveFurni" when action.Number is < -1 or > 7 => "A rotation is from 0 to 7.",
        "Effect" or "HandItem" when action.Number is < 0 or > LargestEffectOrHandItem => $"An effect or a hand item is from 0 to {LargestEffectOrHandItem}.",
        "Whisper" or "Say" or "Alert" when action.Text.Length is 0 or > LongestText => $"A text has 1 to {LongestText} characters.",
        "JoinTeam" when action.Team is not (GameTeam.Red or GameTeam.Green or GameTeam.Blue or GameTeam.Yellow) => "A player joins a team.",
        "AddScore" when action.Team is not (GameTeam.Red or GameTeam.Green or GameTeam.Blue or GameTeam.Yellow) || action.Number is 0 or < -MostPoints or > MostPoints =>
            $"A score goes to a team, with 1 to {MostPoints} points or -1 to -{MostPoints} points.",
        _ => null,
    };
}

/// <summary>A furniture row that the plugin declares with <see cref="FurniDefinitionAttribute"/> and that the emulator accepts.</summary>
public sealed record FurnitureRow(string ItemName, string InteractionName, string PublicName, FurniKind Kind, int Width, int Length, bool CanWalk, bool CanSit, bool CanStack);
