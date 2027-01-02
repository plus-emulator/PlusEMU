using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Users;

namespace Plus.HabboHotel.Helpers;

internal enum HelpPhase
{
    Waiting,
    Offered,
    Running,
    Ended
}

internal sealed class HelpMember(GameClient session)
{
    private const int MaxLines = 8;
    private static readonly TimeSpan LineWindow = TimeSpan.FromSeconds(5);
    private DateTimeOffset _windowStart;
    private int _lines;

    public GameClient Session { get; } = session;
    public Habbo Habbo { get; } = session.GetHabbo();
    public int Id => Habbo.Id;
    public HelpParty Party => new(Habbo.Id, Habbo.Username, Habbo.Look);

    /// <summary>True when this player closed the last window of the case or left the hotel.</summary>
    public bool IsDone { get; set; }

    public bool TryCountLine(DateTimeOffset now)
    {
        if (now - _windowStart >= LineWindow) {
            (_windowStart, _lines) = (now, 0);
        }

        return ++_lines <= MaxLines;
    }
}

internal sealed class HelpCase(GameClient requester, HelpRequestType type, string description, DateTimeOffset now)
{
    private const int MaxKeptMessages = 500;

    public HelpMember Requester { get; } = new(requester);
    public HelpMember? Helper { get; set; }
    public HelpRequestType Type { get; } = type;
    public string Description { get; } = description;
    public DateTimeOffset AskedAt { get; } = now;
    public DateTimeOffset OfferedUntil { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset EndedAt { get; set; }
    public HelpPhase Phase { get; set; }
    public HelpEnd End { get; set; }
    public bool IsReported { get; set; }
    public HashSet<int> Refused { get; } = [];
    public List<HelpMessage> Messages { get; } = [];

    public HelperDuties Duty => Type == HelpRequestType.Help ? HelperDuties.Help : HelperDuties.Tours;

    public HelpMember? PartnerOf(HelpMember member) => member == Requester ? Helper : Requester;

    public void Keep(HelpMessage message)
    {
        if (Messages.Count < MaxKeptMessages) {
            Messages.Add(message);
        }
    }
}
