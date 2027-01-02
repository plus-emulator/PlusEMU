using System.Text;

namespace Plus.HabboHotel.Rooms.Chat.Filter;

internal static class HiddenWords
{
    private const string Replacement = "Bobba";

    // Words match the original text only, so a replacement is never matched again.
    public static string Hide(string message, IReadOnlyCollection<string> words)
    {
        if (words.Count == 0) {
            return message;
        }

        var result = new StringBuilder(message.Length);

        for (var i = 0; i < message.Length;) {
            var match = 0;

            foreach (var word in words) {
                if (word.Length > match && message.AsSpan(i).StartsWith(word, StringComparison.OrdinalIgnoreCase)) {
                    match = word.Length;
                }
            }

            if (match > 0) {
                result.Append(Replacement);
                i += match;
            }
            else {
                result.Append(message[i++]);
            }
        }

        return result.ToString();
    }
}
