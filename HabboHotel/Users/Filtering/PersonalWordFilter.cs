using System.Collections.Immutable;
using Plus.HabboHotel.Rooms.Chat.Filter;

namespace Plus.HabboHotel.Users.Filtering;

/// <summary>The words a player hides from the chat of others. Only this player reads the hidden text.</summary>
public sealed class PersonalWordFilter(IEnumerable<string> words)
{
    public const int MinWordLength = 3;
    public const int MaxWordLength = 30;
    private const int MaxListSize = 1000;
    private const int SizePerWord = 3;

    public ImmutableArray<string> Words { get; private set; } = [.. words];

    public bool Contains(string word) => Words.Contains(word, StringComparer.OrdinalIgnoreCase);

    public bool HasRoomFor(string word) => 1 + Words.Append(word).Sum(each => each.Length + SizePerWord) <= MaxListSize;

    internal void Add(string word) => Words = Words.Add(word);

    internal void Remove(string word) => Words = Words.Remove(word, StringComparer.OrdinalIgnoreCase);

    public string Hide(string message) => HiddenWords.Hide(message, Words);
}
