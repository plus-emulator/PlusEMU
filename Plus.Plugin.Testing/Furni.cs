namespace Plus.Plugin.Testing;

/// <summary>
/// One action that a Wired effect or a furni interaction asked for. Only the values of its kind are set.
/// <see cref="Kind"/> is the name of the method on <see cref="RoomActions"/>, such as <c>SetState</c>.
/// </summary>
/// <param name="Number">The effect, hand item, key, points, rotation, or 1 for a fast teleport.</param>
/// <param name="Text">The state, the message, or the name of a fired trigger.</param>
public sealed record RoomAction(string Kind, AvatarId? Avatar = null, FurniId? Furni = null, Tile? Tile = null, int? Number = null, string Text = "", GameTeam? Team = null);

/// <summary>Keeps the actions of a Wired effect or a furni interaction, with the checks of the plugin process.</summary>
public sealed class ActionRecorder : RoomActions
{
    private const int MostActions = 256;

    private readonly IReadOnlyDictionary<Type, string> _triggers;
    private readonly List<RoomAction> _actions = [];

    internal ActionRecorder(IReadOnlyDictionary<Type, string> triggers) => _triggers = triggers;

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

        _actions.Add(action);
    }
}

/// <summary>A furniture row that the plugin declares with <see cref="FurniDefinitionAttribute"/> and that the emulator accepts.</summary>
public sealed record FurnitureRow(string ItemName, string InteractionName, string PublicName, FurniKind Kind, int Width, int Length, bool CanWalk, bool CanSit, bool CanStack);
