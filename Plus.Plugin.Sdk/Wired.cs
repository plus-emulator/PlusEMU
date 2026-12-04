namespace Plus.Plugin;

/// <summary>What a Wired box or a furniture interaction needs to know. The emulator sends only what is asked for.</summary>
[Flags]
public enum HookContext
{
    None = 0,

    /// <summary>
    /// The avatar that caused the event. A box with an <see cref="AvatarSourceField"/> gets the avatars of the source that the room owner chose
    /// instead: an effect runs once per avatar and a condition is checked once per avatar, each time with that avatar in <see cref="WiredHook.Actor"/>.
    /// </summary>
    Actor = 1,

    /// <summary>The furni that caused the event.</summary>
    EventFurni = 2,

    /// <summary>The avatars and furni that selectors of the stack picked.</summary>
    Selection = 4,

    /// <summary>The furni that the room owner picked in the box, with position and state.</summary>
    PickedFurni = 8,

    /// <summary>The avatars on the tiles of each picked furni. They come in <see cref="WiredHook.Avatars"/>.</summary>
    AvatarsOnPicked = 16,

    /// <summary>
    /// The avatars on the tiles around each picked furni, also on a diagonal: the 8 tiles around a furni of one tile.
    /// They come in <see cref="WiredHook.Avatars"/>.
    /// </summary>
    AvatarsNearPicked = 32,

    /// <summary>The game teams with their scores and members.</summary>
    Teams = 64,

    /// <summary>All avatars in the room. They come in <see cref="WiredHook.Avatars"/>.</summary>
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

/// <summary>
/// Lets the room owner choose where the box takes its avatars from: the avatar of the event, the avatars of the selectors of the stack,
/// or the avatars of the signal. The box needs <see cref="HookContext.Actor"/> to get them.
/// </summary>
public sealed record AvatarSourceField(string Label) : WiredField(Label);

public sealed record FurniSourceField(string Label) : WiredField(Label);

public sealed record DelayField(string Label) : WiredField(Label);

/// <summary>A choice of a game team. The slot holds the <see cref="GameTeam"/> value, from 1 for red to 4 for yellow.</summary>
public sealed record TeamField(string Label, int Slot) : WiredField(Label);

/// <summary>What the room owner set in the box.</summary>
public sealed record WiredSettings(IReadOnlyList<int> Numbers, string Text, IReadOnlyList<FurniId> FurniIds, TimeSpan Delay)
{
    /// <summary>The number in a slot, or the fallback when the box has no value there, for example a box saved before the field existed.</summary>
    public int Number(int slot, int fallback = 0) => slot >= 0 && slot < Numbers.Count ? Numbers[slot] : fallback;

    /// <summary>The team in the slot of a <see cref="TeamField"/>, or <see cref="GameTeam.None"/> when the slot holds no team.</summary>
    public GameTeam Team(int slot)
    {
        var team = (GameTeam)Number(slot);

        return team is >= GameTeam.Red and <= GameTeam.Yellow ? team : GameTeam.None;
    }
}

public sealed record AvatarInfo(AvatarId Id, PlayerId? PlayerId, string Name, Tile Tile, double Height, int Rotation, GameTeam Team, int Effect, int HandItem, bool IsBot);

public sealed record TeamInfo(GameTeam Team, int Score, IReadOnlyList<AvatarId> Members);

/// <param name="Kind">The kind of event that started the stack, one of the names in <see cref="WiredEventKinds"/>, such as "walks_on_furni".</param>
/// <param name="PluginTrigger">The name of the plugin trigger that started the stack, or empty.</param>
public sealed record WiredEventInfo(string Kind, string Text, GameTeam Team, long Value, string PluginTrigger, int Key);

/// <summary>Everything a box gets for one run. Parts that the box did not ask for are empty.</summary>
public sealed record WiredHook(
    RoomId RoomId,
    WiredSettings Settings,
    WiredEventInfo Event,
    AvatarInfo? Actor,
    FurniInfo? EventFurni,
    IReadOnlyList<AvatarId> SelectedAvatars,
    IReadOnlyList<FurniId> SelectedFurniIds,
    IReadOnlyList<FurniInfo> PickedFurni,
    IReadOnlyList<AvatarInfo> Avatars,
    bool GameRunning,
    IReadOnlyList<TeamInfo> Teams);

/// <summary>The answer of a box or an interaction: a list of things for the emulator to do in the room.</summary>
public abstract class RoomActions
{
    public abstract void Teleport(AvatarId avatar, FurniId toFurniId, bool fast = false);
    public abstract void MoveAvatar(AvatarId avatar, Tile to);

    /// <summary>
    /// Sets the state of a furni, at most 64 characters. A furni of an interaction of this plugin takes any text. Any other furni takes only
    /// a number below its count of states, as the Toggle State box gives it, and never a Wired box.
    /// </summary>
    public abstract void SetState(FurniId furniId, string state);

    public abstract void MoveFurni(FurniId furniId, Tile to, int? rotation = null);
    public abstract void Effect(AvatarId avatar, int effectId);
    public abstract void HandItem(AvatarId avatar, int handItemId);
    public abstract void Whisper(AvatarId avatar, string text);
    public abstract void Say(AvatarId avatar, string text);
    public abstract void Alert(AvatarId avatar, string text);
    public abstract void JoinTeam(AvatarId avatar, GameTeam team);
    public abstract void LeaveTeam(AvatarId avatar);
    public abstract void AddScore(GameTeam team, int points);
    public abstract void FireTrigger<TTrigger>(AvatarId? avatar = null, FurniId? furniId = null, int key = 0) where TTrigger : IWiredTrigger;

    /// <summary>Raises the emulator's own collision trigger for an avatar and a furni.</summary>
    public abstract void Collision(AvatarId avatar, FurniId furniId);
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

public sealed record FurniUse(RoomId RoomId, FurniInfo Furni, AvatarInfo Avatar, int Request, bool HasRights);

public sealed record FurniStep(RoomId RoomId, FurniInfo Furni, AvatarInfo Avatar);

public sealed record FurniPlacement(RoomId RoomId, FurniInfo Furni, PlayerId PlayerId);

public sealed record FurniMove(RoomId RoomId, FurniInfo Furni, Tile From, int FromRotation, PlayerId PlayerId);

/// <summary>Makes a furni with this interaction name a ball, with the plugin's own numbers.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class FurniBallAttribute(string name) : Attribute
{
    public string Name { get; } = name;
}

public interface IFurniBall
{
    /// <summary>The emulator reads it when the plugin starts, and again after a setting of the plugin changes.</summary>
    BallParameters Parameters { get; }
}

public sealed record BallParameters
{
    /// <summary>How many tiles a kick sends the ball.</summary>
    public int KickPower { get; init; } = 6;

    /// <summary>How many tiles a dribble moves the ball. A dribble is a step into the ball during a walk.</summary>
    public int DribblePower { get; init; } = 1;

    /// <summary>The wait between two moves of a slow ball, in milliseconds. A faster ball waits this time divided by its speed.</summary>
    public int StepMilliseconds { get; init; } = 500;

    /// <summary>The furni state for each speed, from speed 0 up. Without it the emulator uses its own states.</summary>
    public IReadOnlyList<string>? States { get; init; }

    /// <summary>The weight of the chance that the ball rolls past an avatar in its way.</summary>
    public int AvatarPass { get; init; } = 1;

    /// <summary>The weight of the chance that the ball stops at an avatar in its way.</summary>
    public int AvatarStop { get; init; } = 1;

    /// <summary>The weight of the chance that the ball bounces back from an avatar in its way.</summary>
    public int AvatarBounce { get; init; } = 1;

    /// <summary>How many times the ball may turn around at a blocked tile in one move before it stops.</summary>
    public int MaxTurns { get; init; } = 2;

    /// <summary>How long the goal flashes after a score, in milliseconds.</summary>
    public int GoalFlashMilliseconds { get; init; } = 2000;
}

/// <summary>
/// Declares the furniture row of a Wired box, a furni interaction or a ball, so the owner does not add it by hand.
/// It goes on the class that has the <see cref="WiredEffectAttribute"/>, <see cref="WiredConditionAttribute"/>, <see cref="WiredTriggerAttribute"/>,
/// <see cref="FurniInteractionAttribute"/> or <see cref="FurniBallAttribute"/>. The row gets the interaction name of that attribute.
/// The emulator adds the row when the hotel has no furni with this item name. Selling the furni stays the owner's choice.
/// </summary>
/// <param name="name">The item name of the furni. It starts with the plugin id and an underscore.</param>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class FurniDefinitionAttribute(string name) : Attribute
{
    public string Name { get; } = name;

    /// <summary>The name that players see.</summary>
    public string PublicName { get; init; } = "";

    public FurniKind Kind { get; init; } = FurniKind.Floor;
    public int Width { get; init; } = 1;
    public int Length { get; init; } = 1;
    public bool CanWalk { get; init; }
    public bool CanSit { get; init; }
    public bool CanStack { get; init; } = true;
}
