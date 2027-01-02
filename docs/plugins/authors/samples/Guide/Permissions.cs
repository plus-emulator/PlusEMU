using Plus.Plugin;

namespace Guide;

#region keys
/// <summary>Every permission key of the plugin. Code names the field, never the text, so a typo does not compile.</summary>
public static class Permissions
{
    [PermissionKey(Description = "Gets a larger reward")]
    public const string Vip = "guide.vip";

    [PermissionKey(Description = "Extra credits per reward", HasNumber = true)]
    public const string RewardBonus = "guide.reward_bonus";

    [PermissionKey(Description = "Walks without the click limit")]
    public const string FastWalk = "guide.fast_walk";

    [PermissionKey(Description = "Enters the rooms for VIPs")]
    public const string VipRooms = "guide.vip_rooms";

    /// <summary>A command names its key in <see cref="CommandAttribute.Permission"/>, which declares it.</summary>
    public const string Give = "guide.give";

    public const string CopyRoom = "guide.copy_room";

    public const string Catalog = "guide.catalog";
}
#endregion
