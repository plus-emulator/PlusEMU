namespace Plus.HabboHotel.Navigator;

public enum NavigatorSearchFilter
{
    Anything,
    RoomName,
    Owner,
    Tag,
    Group
}

public readonly record struct NavigatorQuery(NavigatorSearchFilter Filter, string Text)
{
    private static readonly (string Prefix, NavigatorSearchFilter Filter)[] Prefixes =
    [
        ("roomname:", NavigatorSearchFilter.RoomName),
        ("owner:", NavigatorSearchFilter.Owner),
        ("tag:", NavigatorSearchFilter.Tag),
        ("group:", NavigatorSearchFilter.Group)
    ];

    public static NavigatorQuery Parse(string filter)
    {
        foreach (var (prefix, type) in Prefixes) {
            if (filter.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) {
                return new(type, filter[prefix.Length..].Trim());
            }
        }

        return new(NavigatorSearchFilter.Anything, filter.Trim());
    }
}
