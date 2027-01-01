using System.Text;

namespace Plus.HabboHotel.Rooms.Instance;

public class FilterComponent
{
    private const int MaxWordLength = 15;
    private const int MaxWords = 100;

    private Room? _instance;
    private readonly IRoomFilterStore _store;

    internal FilterComponent(Room instance, IRoomFilterStore store)
    {
        _instance = instance;
        _store = store;
    }

    public bool AddFilter(string word)
    {
        if (_instance is not { } room) {
            return false;
        }

        var words = room.WordFilterList;

        if (word.Length is 0 or > MaxWordLength || words.Count >= MaxWords || words.Contains(word, StringComparer.OrdinalIgnoreCase)) {
            return false;
        }

        _store.Add(room.Id, word);
        room.WordFilterList = [.. words, word];

        return true;
    }

    public bool RemoveFilter(string word)
    {
        if (_instance is not { } room) {
            return false;
        }

        var words = room.WordFilterList;

        if (!words.Contains(word)) {
            return false;
        }

        _store.Remove(room.Id, word);
        room.WordFilterList = [.. words.Where(existing => existing != word)];

        return true;
    }

    // Words match the original text only, so a replacement is never matched again.
    public string CheckMessage(string message)
    {
        if (_instance is not { } room) {
            return message;
        }

        var words = room.WordFilterList;
        var result = new StringBuilder(message.Length);

        for (var i = 0; i < message.Length;) {
            var match = 0;

            foreach (var word in words) {
                if (word.Length > match && message.AsSpan(i).StartsWith(word, StringComparison.OrdinalIgnoreCase)) {
                    match = word.Length;
                }
            }

            if (match > 0) {
                result.Append("Bobba");
                i += match;
            }
            else {
                result.Append(message[i++]);
            }
        }

        return result.ToString().TrimEnd(' ');
    }

    public void Cleanup()
    {
        _instance = null;
    }
}
