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
    private readonly IReadOnlyDictionary<Type, string> _triggers;
    private readonly List<RoomAction> _actions = [];

    internal ActionRecorder(IReadOnlyDictionary<Type, string> triggers) => _triggers = triggers;

    public IReadOnlyList<RoomAction> Actions => _actions;

    public override void Teleport(AvatarId avatar, FurniId toFurniId, bool fast = false) => throw new NotImplementedException();
    public override void MoveAvatar(AvatarId avatar, Tile to) => throw new NotImplementedException();
    public override void SetState(FurniId furniId, string state) => throw new NotImplementedException();
    public override void MoveFurni(FurniId furniId, Tile to, int? rotation = null) => throw new NotImplementedException();
    public override void Effect(AvatarId avatar, int effectId) => throw new NotImplementedException();
    public override void HandItem(AvatarId avatar, int handItemId) => throw new NotImplementedException();
    public override void Whisper(AvatarId avatar, string text) => throw new NotImplementedException();
    public override void Say(AvatarId avatar, string text) => throw new NotImplementedException();
    public override void Alert(AvatarId avatar, string text) => throw new NotImplementedException();
    public override void JoinTeam(AvatarId avatar, GameTeam team) => throw new NotImplementedException();
    public override void LeaveTeam(AvatarId avatar) => throw new NotImplementedException();
    public override void AddScore(GameTeam team, int points) => throw new NotImplementedException();
    public override void FireTrigger<TTrigger>(AvatarId? avatar = null, FurniId? furniId = null, int key = 0) => throw new NotImplementedException();
    public override void Collision(AvatarId avatar, FurniId furniId) => throw new NotImplementedException();
}

/// <summary>A furniture row that the plugin declares with <see cref="FurniDefinitionAttribute"/> and that the emulator accepts.</summary>
public sealed record FurnitureRow(string ItemName, string InteractionName, string PublicName, FurniKind Kind, int Width, int Length, bool CanWalk, bool CanSit, bool CanStack);
