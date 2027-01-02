namespace Plus.HabboHotel.Helpers;

/// <summary>The kinds of work a helper takes while on duty.</summary>
[Flags]
public enum HelperDuties
{
    None = 0,
    Tours = 1,
    Help = 2,
    ChatReviews = 4
}

public enum HelpRequestType
{
    NewPlayerTour = 0,
    Help = 1,
    Tour = 2,
    BullyReport = 3
}

public enum HelpEnd
{
    Interrupted = 0,
    ByRequester = 1,
    ByHelper = 2
}

public readonly record struct HelpParty(int UserId, string Name, string Figure);

public sealed record HelpMessage(int UserId, string Name, string Text, DateTimeOffset SentAt);

/// <summary>The open request of a player. The name, look, text and room stay empty when the client does not show them for the type.</summary>
public sealed record PendingHelpTicket(HelpRequestType Type, int SecondsAgo, bool IsHelper, string Name = "", string Figure = "", string Description = "", string RoomName = "");
