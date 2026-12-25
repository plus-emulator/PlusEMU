using Plus.HabboHotel.Rooms;

namespace Plus.HabboHotel.Items.Wired.Speech;

/// <summary>Who hears one message when Set Speech Visibility boxes ran for it. The users of all boxes add up, the last box sets the colour.</summary>
public sealed class WiredSpeechAudience
{
    private readonly HashSet<RoomUser> _users = new(ReferenceEqualityComparer.Instance);

    public int IndicatorColour { get; private set; }
    public IReadOnlyCollection<RoomUser> Users => _users;

    public bool Hears(RoomUser user) => _users.Contains(user);

    internal void Add(IEnumerable<RoomUser> users, int colour)
    {
        _users.UnionWith(users);
        IndicatorColour = colour;
    }
}
