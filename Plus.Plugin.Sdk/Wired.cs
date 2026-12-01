namespace Plus.Plugin;

/// <summary>An avatar in a room: a player, a bot or a pet. It is not a player id.</summary>
public readonly record struct AvatarId(int Value);

/// <summary>What a Wired box or a furniture interaction needs to know. The emulator sends only what is asked for.</summary>
[Flags]
public enum HookContext
{
    None = 0,

    /// <summary>The avatar that caused the event.</summary>
    Actor = 1,

    /// <summary>The furni that caused the event.</summary>
    EventFurni = 2,

    /// <summary>The avatars and furni that selectors of the stack picked.</summary>
    Selection = 4,

    /// <summary>The furni that the room owner picked in the box, with position and state.</summary>
    PickedFurni = 8,
    AvatarsOnPicked = 16,
    AvatarsNearPicked = 32,
    Teams = 64,
    RoomAvatars = 128,
}

[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class WiredEffectAttribute(string name) : Attribute
{
    /// <summary>The interaction name of the box furni. It starts with the plugin id and an underscore.</summary>
    public string Name { get; } = name;
    public HookContext Needs { get; init; }

    /// <summary>True for an effect that runs when the conditions of the stack fail.</summary>
    public bool Else { get; init; }
}

[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class WiredConditionAttribute(string name) : Attribute
{
    public string Name { get; } = name;
    public HookContext Needs { get; init; }
}

[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class WiredTriggerAttribute(string name) : Attribute
{
    public string Name { get; } = name;

    /// <summary>The number setting that must equal the key of a fired trigger. -1 lets every key through.</summary>
    public int MatchSlot { get; init; } = -1;
}

public interface IWiredBox
{
    /// <summary>The editor window of the box in the client.</summary>
    WiredEditor Editor => WiredEditor.Form();
}

/// <summary>Runs while the room waits. It is short, makes no calls and answers with actions.</summary>
public interface IWiredEffect : IWiredBox
{
    void Run(WiredHook hook, RoomActions actions);
}

public interface IWiredCondition : IWiredBox
{
    bool Check(WiredHook hook);
}

/// <summary>A trigger that the plugin fires itself, with <see cref="RoomActions.FireTrigger{TTrigger}"/> or <see cref="IRooms.FireTriggerAsync{TTrigger}"/>.</summary>
public interface IWiredTrigger : IWiredBox;

public abstract record WiredEditor
{
    /// <summary>The editor of a box that the emulator has, by its interaction name.</summary>
    public static WiredEditor Existing(string builtInBox) => new ExistingEditor(builtInBox);

    /// <summary>An editor that the client builds from these fields. It needs no client code.</summary>
    public static WiredEditor Form(params WiredField[] fields) => new FormEditor(fields);

    /// <summary>An editor that the client part of the plugin registers under this name.</summary>
    public static WiredEditor Client(string component, params WiredField[] fields) => new ClientEditor(component, fields);
}

public sealed record ExistingEditor(string BuiltInBox) : WiredEditor;

public sealed record FormEditor(IReadOnlyList<WiredField> Fields) : WiredEditor;

public sealed record ClientEditor(string Component, IReadOnlyList<WiredField> Fields) : WiredEditor;

/// <summary>One field of a box. Number, check and choice fields are stored in a number slot. A box has one text.</summary>
public abstract record WiredField(string Label);

public sealed record NumberField(string Label, int Slot, int Min, int Max, int Default) : WiredField(Label);

public sealed record CheckField(string Label, int Slot, bool Default) : WiredField(Label);

public sealed record ChoiceField(string Label, int Slot, IReadOnlyList<string> Options, int Default) : WiredField(Label);

public sealed record TextField(string Label, int MaxLength) : WiredField(Label);

public sealed record FurniPickerField(string Label, int Max) : WiredField(Label);

public sealed record AvatarSourceField(string Label) : WiredField(Label);

public sealed record FurniSourceField(string Label) : WiredField(Label);

public sealed record DelayField(string Label) : WiredField(Label);

/// <summary>What the room owner set in the box.</summary>
public sealed record WiredSettings(IReadOnlyList<int> Numbers, string Text, IReadOnlyList<int> FurniIds, TimeSpan Delay);

public sealed record AvatarInfo(AvatarId Id, int? PlayerId, string Name, Tile Tile, double Height, int Rotation, GameTeam Team, int Effect, int HandItem, bool IsBot);

public sealed record TeamInfo(GameTeam Team, int Score, IReadOnlyList<AvatarId> Members);

/// <param name="Kind">The kind of event that started the stack, such as "walks_on_furni".</param>
/// <param name="PluginTrigger">The name of the plugin trigger that started the stack, or empty.</param>
public sealed record WiredEventInfo(string Kind, string Text, GameTeam Team, long Value, string PluginTrigger, int Key);

/// <summary>Everything a box gets for one run. Parts that the box did not ask for are empty.</summary>
public sealed record WiredHook(
    int RoomId,
    WiredSettings Settings,
    WiredEventInfo Event,
    AvatarInfo? Actor,
    FurniInfo? EventFurni,
    IReadOnlyList<AvatarId> SelectedAvatars,
    IReadOnlyList<int> SelectedFurniIds,
    IReadOnlyList<FurniInfo> PickedFurni,
    IReadOnlyList<AvatarInfo> Avatars,
    bool GameRunning,
    IReadOnlyList<TeamInfo> Teams);

/// <summary>The answer of a box or an interaction: a list of things for the emulator to do in the room.</summary>
public abstract class RoomActions
{
    public abstract void Teleport(AvatarId avatar, int toFurniId, bool fast = false);
    public abstract void MoveAvatar(AvatarId avatar, Tile to);
    public abstract void SetState(int furniId, string state);
    public abstract void MoveFurni(int furniId, Tile to, int? rotation = null);
    public abstract void Effect(AvatarId avatar, int effectId);
    public abstract void HandItem(AvatarId avatar, int handItemId);
    public abstract void Whisper(AvatarId avatar, string text);
    public abstract void Say(AvatarId avatar, string text);
    public abstract void Alert(AvatarId avatar, string text);
    public abstract void JoinTeam(AvatarId avatar, GameTeam team);
    public abstract void LeaveTeam(AvatarId avatar);
    public abstract void AddScore(GameTeam team, int points);
    public abstract void FireTrigger<TTrigger>(AvatarId? avatar = null, int? furniId = null, int key = 0) where TTrigger : IWiredTrigger;

    /// <summary>Raises the emulator's own collision trigger for an avatar and a furni.</summary>
    public abstract void Collision(AvatarId avatar, int furniId);
}

/// <summary>Makes a class the behaviour of a furni with this interaction name.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class FurniInteractionAttribute(string name) : Attribute
{
    public string Name { get; } = name;
    public HookContext Needs { get; init; }
}

/// <summary>A class overrides only the steps it needs. The emulator asks the plugin only for those.</summary>
public interface IFurniInteraction
{
    void OnUse(FurniUse use, RoomActions actions) { }
    void OnWalkOn(FurniStep step, RoomActions actions) { }
    void OnWalkOff(FurniStep step, RoomActions actions) { }
    void OnPlace(FurniPlacement placement, RoomActions actions) { }
    void OnMove(FurniMove move, RoomActions actions) { }
}

public sealed record FurniUse(int RoomId, FurniInfo Furni, AvatarInfo Avatar, int Request, bool HasRights);

public sealed record FurniStep(int RoomId, FurniInfo Furni, AvatarInfo Avatar);

public sealed record FurniPlacement(int RoomId, FurniInfo Furni, int PlayerId);

public sealed record FurniMove(int RoomId, FurniInfo Furni, Tile From, int FromRotation, int PlayerId);

/// <summary>Makes a furni with this interaction name a ball, with the plugin's own numbers.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class FurniBallAttribute(string name) : Attribute
{
    public string Name { get; } = name;
}

public interface IFurniBall
{
    BallParameters Parameters { get; }
}

public sealed record BallParameters
{
    public int KickPower { get; init; } = 6;
    public int DribblePower { get; init; } = 1;
    public int StepMilliseconds { get; init; } = 500;

    /// <summary>The furni state for each speed. Without it the emulator uses its own states.</summary>
    public IReadOnlyList<string>? States { get; init; }

    public int AvatarPass { get; init; } = 1;
    public int AvatarStop { get; init; } = 1;
    public int AvatarBounce { get; init; } = 1;
    public int MaxTurns { get; init; } = 2;
    public int GoalFlashMilliseconds { get; init; } = 2000;
}
