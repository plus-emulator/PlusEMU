using Dapper;
using Plus.Database;

namespace Plus.HabboHotel.Navigator;

public interface INavigatorSearchStore
{
    IReadOnlyList<uint> FindWithRights(int userId, int limit);
    IReadOnlyList<uint> Search(NavigatorQuery query, int limit, IReadOnlySet<int> hiddenOwners);
}

public sealed class NavigatorSearchStore(IDatabase database) : INavigatorSearchStore
{
    private const string OwnerMatches = "r.owner = (SELECT id FROM users WHERE username = @text LIMIT 1)";
    private const string NameMatches = "r.caption REGEXP @wordStart";
    private const string TagMatches = "FIND_IN_SET(@text, r.tags) > 0";

    public IReadOnlyList<uint> Search(NavigatorQuery query, int limit, IReadOnlySet<int> hiddenOwners)
    {
        var condition = query.Filter switch
        {
            NavigatorSearchFilter.RoomName => NameMatches,
            NavigatorSearchFilter.Owner => OwnerMatches,
            NavigatorSearchFilter.Tag => TagMatches,
            NavigatorSearchFilter.Group => "EXISTS (SELECT 1 FROM `groups` g WHERE g.room_id = r.id AND g.name REGEXP @wordStart)",
            _ => $"{OwnerMatches} OR {NameMatches} OR {TagMatches}"
        };
        var ownerFirst = query.Filter == NavigatorSearchFilter.Anything ? $"({OwnerMatches}) DESC, " : "";
        var visible = hiddenOwners.Count == 0 ? "" : "AND r.owner NOT IN @hiddenOwners ";
        using var connection = database.Connection();

        return connection.Query<uint>($"SELECT r.id FROM rooms r WHERE r.state <> 'invisible' {visible}AND ({condition}) ORDER BY {ownerFirst}r.users_now DESC, r.id LIMIT @limit",
            new { text = query.Text, wordStart = WordStart(query.Text), limit, hiddenOwners }).ToArray();
    }

    public IReadOnlyList<uint> FindWithRights(int userId, int limit)
    {
        using var connection = database.Connection();

        return connection.Query<uint>("SELECT room_id FROM room_rights WHERE user_id=@userId LIMIT @limit", new { userId, limit }).ToArray();
    }

    // Matches the text at the start of any word, so "lab" finds "Wired lab" but not "Collaboration".
    private static string WordStart(string text) =>
        "(^|[^[:alnum:]])" + string.Concat(text.Select(c => char.IsAsciiLetterOrDigit(c) || !char.IsAscii(c) ? c.ToString() : "\\" + c));
}
