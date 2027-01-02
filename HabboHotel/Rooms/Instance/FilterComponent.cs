using Plus.HabboHotel.Rooms.Chat.Filter;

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

    public string CheckMessage(string message) =>
        _instance is { } room ? HiddenWords.Hide(message, room.WordFilterList).TrimEnd(' ') : message;

    public void Cleanup()
    {
        _instance = null;
    }
}
