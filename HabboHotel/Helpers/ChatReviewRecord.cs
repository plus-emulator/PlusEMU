using System.Text.RegularExpressions;

namespace Plus.HabboHotel.Helpers;

/// <summary>The chat of a review as one text, in the form the client reads.</summary>
public static class ChatReviewRecord
{
    /// <summary>
    /// Writes one line per message: the time, the number of the player and the text. The suspect has number 0. The names of the
    /// players become ***. Returns null when the suspect said nothing.
    /// </summary>
    public static string? Write(IReadOnlyList<ChatReviewLine> lines, int suspectId, IReadOnlyCollection<string> names) => throw new NotImplementedException();
}
