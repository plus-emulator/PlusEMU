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
    public static NavigatorQuery Parse(string filter) => throw new NotImplementedException();
}
