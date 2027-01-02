using System.Collections.Concurrent;
using Plus.Plugins;

namespace Plus.Tests.Plugins;

internal sealed partial class FakeHotel
{
    private readonly Lock _catalogLock = new();
    private (int Revision, CatalogPageData[] Pages) _catalog = (1, []);
    private Action? _afterCatalogRead;

    /// <summary>Loads the catalogue again with these pages.</summary>
    public void LoadCatalog(params CatalogPageData[] pages)
    {
        lock (_catalogLock) {
            _catalog = (_catalog.Revision + 1, pages);
        }
    }

    /// <summary>Runs once, right after the next read of the pages.</summary>
    public void AfterNextCatalogRead(Action then) => _afterCatalogRead = then;

    public (int Revision, CatalogPageData[] Pages) CatalogPages()
    {
        (int, CatalogPageData[]) load;

        lock (_catalogLock) {
            load = _catalog;
        }

        Interlocked.Exchange(ref _afterCatalogRead, null)?.Invoke();

        return load;
    }

    public int CatalogRevision()
    {
        lock (_catalogLock) {
            return _catalog.Revision;
        }
    }

    /// <summary>The texts and rooms that plugins asked the word filter about, in order.</summary>
    public ConcurrentQueue<(string Text, int RoomId)> FilterAsks { get; } = new();

    /// <summary>The text that the word filter puts in the place of "bad".</summary>
    public string BadWordReplacement { get; set; } = "***";

    /// <summary>What the own word filter of a player makes of a text, by player id. A player who is not here hides nothing.</summary>
    public ConcurrentDictionary<int, Func<string, string>> Hides { get; } = new();

    /// <summary>The texts and readers that plugins asked the word filters of players about, in order.</summary>
    public ConcurrentQueue<(string Text, int[] Readers)> HideAsks { get; } = new();

    public IReadOnlyList<(int PlayerId, string Text)> HideFor(string text, IReadOnlyList<int> playerIds)
    {
        HideAsks.Enqueue((text, [.. playerIds]));

        return [.. playerIds.Where(Hides.ContainsKey).Select(id => (PlayerId: id, Text: Hides[id](text))).Where(hidden => hidden.Text != text)];
    }

    public (string Text, bool HasBannedWord) FilterText(string text, int roomId)
    {
        FilterAsks.Enqueue((text, roomId));

        return (text.Replace("bad", BadWordReplacement), text.Contains("spam"));
    }
}
