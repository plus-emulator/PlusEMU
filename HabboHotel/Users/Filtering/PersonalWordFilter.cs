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

    public bool Contains(string word) => throw new NotImplementedException();

    public bool HasRoomFor(string word) => throw new NotImplementedException();

    internal void Add(string word) => throw new NotImplementedException();

    internal void Remove(string word) => throw new NotImplementedException();

    public string Hide(string message) => throw new NotImplementedException();
}
