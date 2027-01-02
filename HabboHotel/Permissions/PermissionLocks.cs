namespace Plus.HabboHotel.Permissions;

/// <summary>The rows of the hotel that are open only to players with a permission key.</summary>
internal static class PermissionLocks
{
    public static readonly IReadOnlyList<(string Table, string Column)> All =
    [
        ("catalog_pages", "required_permission"),
        ("navigator_categories", "required_permission"),
        ("room_models", "required_permission"),
        ("room_chat_styles", "required_permission"),
        ("badge_definitions", "required_right"),
    ];
}
