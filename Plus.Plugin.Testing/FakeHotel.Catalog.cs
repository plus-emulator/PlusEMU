using System.Text.RegularExpressions;

namespace Plus.Plugin.Testing;

public sealed partial class FakeHotel
{
    /// <summary>Loads the catalogue with these pages. Each load gets a new revision.</summary>
    public void LoadCatalog(params CatalogPageInfo[] pages) => _catalog.Load(pages);

    /// <summary>Adds a word to the word filter of the hotel, with the text that takes its place.</summary>
    public void AddFilteredWord(string word, string replacement) => _wordFilter.Add(word, replacement, false);

    /// <summary>Adds a word that the hotel bans players for. The word filter replaces it with "bobba".</summary>
    public void AddBannedWord(string word) => AddBannedWord(word, "bobba");

    /// <summary>Adds a word that the hotel bans players for, with the text that takes its place.</summary>
    public void AddBannedWord(string word, string replacement) => _wordFilter.Add(word, replacement, true);

    /// <summary>The player whispers to another player in their room. It goes the way of <see cref="SayAsync(FakePlayer, string, ChatKind)"/>, but a whisper runs no command.</summary>
    public async Task<ChatResult> WhisperAsync(FakePlayer player, FakePlayer target, string text)
    {
        RequireRunning();
        var room = RequireRoom(player);

        return RequireRoom(target) == room
            ? await ChatAsync(player, room, text, ChatKind.Whisper, target, [target])
            : throw new InvalidOperationException($"{target} is in another room than {player}.");
    }
}

internal sealed class FakeCatalog(FakeHotel hotel) : ICatalog
{
    private CatalogPages _loaded = new(1, []);

    public void Load(CatalogPageInfo[] pages)
    {
        if (pages.GroupBy(page => page.Id).FirstOrDefault(same => same.Count() > 1) is { } twice) {
            throw new ArgumentException($"Two catalogue pages have the id {twice.Key}.", nameof(pages));
        }

        _loaded = new(_loaded.Revision + 1, [.. pages.OrderBy(page => page.Id).Select(page => page with { Caption = page.Caption ?? "", Texts = [.. page.Texts ?? []], RequiredPermission = page.RequiredPermission ?? "" })]);
    }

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
    private const int MostReaders = 500;

    private readonly List<(string Word, string Replacement, bool Banned)> _words = [];

    public void Add(string word, string replacement, bool banned)
    {
        ArgumentException.ThrowIfNullOrEmpty(word);
        _words.Add((word, replacement, banned));
    }

    public async ValueTask<FilteredText> CheckAsync(string text, RoomId? room = null)
    {
        await hotel.CallAsync(null, false);
        RequireShort(text);
        var end = text.TrimEnd(' ').Length;
        var filtered = text[..end];

        foreach (var (word, replacement, _) in _words) {
            filtered = filtered.Replace(word, replacement, StringComparison.OrdinalIgnoreCase);
        }

        if (room is { } id && hotel.Rooms.Room(id) is { Loaded: true, FilteredWords.Count: > 0 } loaded) {
            filtered = Hide(filtered, loaded.FilteredWords);
        }

        var letters = text.Replace(" ", "").Replace(".", "").Replace("_", "");

        return new(filtered.TrimEnd(' ') + text[end..], _words.Any(row => row.Banned && letters.Contains(row.Word, StringComparison.OrdinalIgnoreCase)));
    }

    public async ValueTask<IReadOnlyDictionary<PlayerId, string>> HideForAsync(string text, IReadOnlyCollection<PlayerId> readers)
    {
        var ids = readers.ToHashSet();

        if (ids.Count == 0) {
            return new Dictionary<PlayerId, string>();
        }

        await hotel.CallAsync(null, false);
        RequireShort(text);

        if (ids.Count > MostReaders) {
            throw new PluginCallException(CallError.Invalid, $"One call takes at most {MostReaders} readers.");
        }

        return hotel.Known.Where(player => player.IsOnline && player.HiddenWords.Count > 0 && ids.Contains(player.Id))
            .Select(player => (player.Id, Text: Hide(text, player.HiddenWords)))
            .Where(shown => shown.Text != text)
            .ToDictionary(shown => shown.Id, shown => shown.Text);
    }

    private static void RequireShort(string text)
    {
        if (text.Length > LongestText) {
            throw new PluginCallException(CallError.Invalid, $"The text has {text.Length} characters. The limit is {LongestText}.");
        }
    }

    // The longest word wins, and a replacement is never replaced again.
    private static string Hide(string text, IEnumerable<string> words) =>
        Regex.Replace(text, string.Join('|', words.OrderByDescending(word => word.Length).Select(Regex.Escape)), "Bobba", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
}
