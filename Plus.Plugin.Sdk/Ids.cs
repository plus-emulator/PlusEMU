using System.Globalization;

namespace Plus.Plugin;

/// <summary>A player account. It is not an avatar id.</summary>
public readonly record struct PlayerId(int Value)
{
    public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>An avatar in a room: a player, a bot or a pet. It is not a player id.</summary>
public readonly record struct AvatarId(int Value)
{
    public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);
}

public readonly record struct RoomId(int Value)
{
    public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>One furni in a room or an inventory. It is not a furniture definition id.</summary>
public readonly record struct FurniId(int Value)
{
    public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);
}
