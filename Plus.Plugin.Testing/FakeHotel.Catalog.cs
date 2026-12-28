using System.Text.RegularExpressions;

namespace Plus.Plugin.Testing;

public sealed partial class FakeHotel
{
    /// <summary>Loads the catalogue with these pages, which are the pages that are switched on. Each load gets a new revision.</summary>
    public void LoadCatalog(params CatalogPageInfo[] pages) => _catalog.Load(pages);

    /// <summary>Adds a word to the word filter of the hotel, with the text that takes its place.</summary>
    public void AddFilteredWord(string word, string replacement)
    {
        ArgumentException.ThrowIfNullOrEmpty(word);
        _wordFilter.Words.Add((word, replacement));
    }

    /// <summary>Adds a word that the hotel bans players for.</summary>
    public void AddBannedWord(string word)
    {
        ArgumentException.ThrowIfNullOrEmpty(word);
        _wordFilter.BannedWords.Add(word);
    }

    /// <summary>Adds a word that the hotel bans players for, with the text that takes its place.</summary>
    public void AddBannedWord(string word, string replacement) => throw new NotImplementedException();

    /// <summary>The player whispers to another player in their room. It goes the way of <see cref="SayAsync"/>, but a whisper runs no command.</summary>
    public async Task<ChatResult> WhisperAsync(FakePlayer player, FakePlayer target, string text)
    {
        RequireRunning();
        var room = RequireRoom(player);

        return RequireRoom(target) == room
            ? await ChatAsync(player, room, text, ChatKind.Whisper, target)
            : throw new InvalidOperationException($"{target} is in another room than {player}.");
    }
}

internal sealed class FakeCatalog(FakeHotel hotel) : ICatalog
{
    private CatalogPages _loaded = new(1, []);

    public void Load(CatalogPageInfo[] pages) => _loaded = new(_loaded.Revision + 1, [.. pages.OrderBy(page => page.Id)]);

    public async ValueTask<CatalogPages> PagesAsync()
    {
        await hotel.CallAsync(null, false);

        return _loaded;
    }

    public async ValueTask<int> RevisionAsync() => (await PagesAsync()).Revision;
}

internal sealed class FakeWordFilter(FakeHotel hotel) : IWordFilter
{
    private const int LongestText = 4096;

    public List<(string Word, string Replacement)> Words { get; } = [];
    public List<string> BannedWords { get; } = [];

    public async ValueTask<FilteredText> CheckAsync(string text, RoomId? room = null)
    {
        await hotel.CallAsync(null, false);

        if (text.Length > LongestText) {
            throw new PluginCallException(CallError.Invalid, $"The text has {text.Length} characters. The limit is {LongestText}.");
        }

        var end = text.TrimEnd(' ').Length;
        var filtered = text[..end];

        foreach (var (word, replacement) in Words) {
            filtered = filtered.Replace(word, replacement, StringComparison.OrdinalIgnoreCase);
        }

        if (room is { } id && hotel.Rooms.Room(id) is { Loaded: true, FilteredWords.Count: > 0 } loaded) {
            // The longest word wins, and a replacement is never replaced again.
            var words = string.Join('|', loaded.FilteredWords.OrderByDescending(word => word.Length).Select(Regex.Escape));
            filtered = Regex.Replace(filtered, words, "Bobba", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        var letters = text.Replace(" ", "").Replace(".", "").Replace("_", "");

        return new(filtered.TrimEnd(' ') + text[end..], BannedWords.Any(word => letters.Contains(word, StringComparison.OrdinalIgnoreCase)));
    }
}
