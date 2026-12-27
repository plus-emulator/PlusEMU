using Plus.Plugin;

namespace Plus.PluginHost;

/// <summary>The catalogue of the hotel, as one plugin reads it.</summary>
internal sealed class HostCatalog : ICatalog
{
    public ValueTask<CatalogPages> PagesAsync() => throw new NotImplementedException();

    public ValueTask<int> RevisionAsync() => throw new NotImplementedException();
}

/// <summary>The word filter of the hotel, as one plugin uses it.</summary>
internal sealed class HostWordFilter : IWordFilter
{
    public ValueTask<FilteredText> CheckAsync(string text, RoomId? room = null) => throw new NotImplementedException();
}
