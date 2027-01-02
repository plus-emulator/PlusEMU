using System.Globalization;
using System.Text.RegularExpressions;

namespace Plus.HabboHotel.Helpers;

/// <summary>The chat of a review as one text, in the form the client reads.</summary>
public static class ChatReviewRecord
{
    /// <summary>
    /// Writes one line per message: the time, the number of the player and the text. The suspect has number 0. The names of the
    /// players become ***. Returns null when the suspect said nothing.
    /// </summary>
    public static string? Write(IReadOnlyList<ChatReviewLine> lines, int suspectId, IReadOnlyCollection<string> names)
    {
        if (!lines.Any(line => line.UserId == suspectId)) {
            return null;
        }

        var numbers = new Dictionary<int, int> { [suspectId] = 0 };
        var hidden = names.Count == 0 ? null : new Regex(
            $@"(?<![\p{{L}}\p{{N}}])(?:{string.Join('|', names.OrderByDescending(name => name.Length).Select(Regex.Escape))})(?![\p{{L}}\p{{N}}])",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        return string.Join('\r', lines.Select(line =>
        {
            numbers.TryAdd(line.UserId, numbers.Count);

            return $"{line.SentAt.UtcDateTime.ToString("yyyy-MM-dd-HH-mm-ss", CultureInfo.InvariantCulture)};{numbers[line.UserId]};{Clean(line.Text, hidden)}";
        }));
    }

    // The client splits lines at \r and fields at the semicolon.
    private static string Clean(string text, Regex? hidden)
    {
        text = text.Replace('\r', ' ').Replace('\n', ' ').Replace(';', ',').Replace('<', '‹').Replace('>', '›');

        return hidden?.Replace(text, "***") ?? text;
    }
}
