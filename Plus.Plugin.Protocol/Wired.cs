namespace Plus.Plugin.Protocol;

internal enum WiredBoxKind : byte
{
    Effect = 1,
    Condition = 2,
    Trigger = 3,
}

/// <summary>How the client draws the editor window of a plugin box.</summary>
internal enum WiredEditorWay : byte
{
    /// <summary>The editor of a built-in box of the same kind. The box name is in <see cref="WiredBoxSpec.Editor"/>.</summary>
    Existing = 1,

    /// <summary>A form that the client builds from the fields.</summary>
    Form = 2,

    /// <summary>An editor of the plugin's client part. Its name is in <see cref="WiredBoxSpec.Editor"/>. The fields check a save.</summary>
    Client = 3,
}

/// <summary>The kinds of field of a plugin box. Number, check, choice and team fields are stored in a number slot.</summary>
internal enum WiredFieldKind : byte
{
    Number = 1,
    Check = 2,
    Choice = 3,
    Text = 4,
    FurniPicker = 5,
    AvatarSource = 6,
    FurniSource = 7,
    Delay = 8,
    Team = 9,
}

/// <summary>What a plugin box needs to know. The values are those of the SDK's <c>HookContext</c>.</summary>
[Flags]
internal enum WiredNeeds
{
    None = 0,
    Actor = 1,
    EventFurni = 2,
    Selection = 4,
    PickedFurni = 8,
    AvatarsOnPicked = 16,
    AvatarsNearPicked = 32,
    Teams = 64,
    RoomAvatars = 128,
    All = 255,
}

/// <summary>
/// The actions that a plugin box can answer with. Fields of <see cref="WiredAction"/> that an action does not name are 0 or empty.
/// Teleport: Avatar, Furni, Number 1 for fast. MoveAvatar: Avatar, X, Y. SetState: Furni, Text. MoveFurni: Furni, X, Y, Number the rotation or -1.
/// Effect and HandItem: Avatar, Number. Whisper, Say and Alert: Avatar, Text. JoinTeam: Avatar, Number the team. LeaveTeam: Avatar.
/// AddScore: X the team, Number the points. FireTrigger: Text the trigger name, Avatar and Furni or 0, Number the key. Collision: Avatar, Furni.
/// </summary>
internal enum WiredActionKind : byte
{
    Teleport = 1,
    MoveAvatar = 2,
    SetState = 3,
    MoveFurni = 4,
    Effect = 5,
    HandItem = 6,
    Whisper = 7,
    Say = 8,
    Alert = 9,
    JoinTeam = 10,
    LeaveTeam = 11,
    AddScore = 12,
    FireTrigger = 13,
    Collision = 14,
}

internal static class WiredLimits
{
    /// <summary>The most actions in one answer. The emulator applies none of a longer list.</summary>
    public const int MostActions = 256;

    /// <summary>The longest text of a message action, as the Show Message editor allows.</summary>
    public const int LongestText = 400;

    public const int LongestState = 64;

    /// <summary>The number slots of a box run from 0 to this value.</summary>
    public const int LastSlot = 15;

    public const int MostFields = 24;
    public const int MostOptions = 32;
    public const int LongestLabel = 100;
    public const int LongestBoxText = 1000;
    public const int MostPicks = 20;
}
