namespace Plus.Plugin.Testing;

public sealed partial class FakeHotel
{
    /// <summary>Loads the catalogue with these pages, which are the pages that are switched on. Each load gets a new revision.</summary>
    public void LoadCatalog(params CatalogPageInfo[] pages) => throw new NotImplementedException();

    /// <summary>Adds a word to the word filter of the hotel, with the text that takes its place.</summary>
    public void AddFilteredWord(string word, string replacement) => throw new NotImplementedException();

    /// <summary>Adds a word that the hotel bans players for.</summary>
    public void AddBannedWord(string word) => throw new NotImplementedException();

    /// <summary>The player whispers to another player in their room. It goes the way of <see cref="SayAsync"/>.</summary>
    public Task<ChatResult> WhisperAsync(FakePlayer player, FakePlayer target, string text) => throw new NotImplementedException();
}

internal sealed class FakeCatalog : ICatalog
{
    public ValueTask<CatalogPages> PagesAsync() => throw new NotImplementedException();

    public ValueTask<int> RevisionAsync() => throw new NotImplementedException();
}

internal sealed class FakeWordFilter : IWordFilter
{
    public ValueTask<FilteredText> CheckAsync(string text, RoomId? room = null) => throw new NotImplementedException();
}
