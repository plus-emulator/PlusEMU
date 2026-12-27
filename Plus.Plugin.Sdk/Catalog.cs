namespace Plus.Plugin;

/// <summary>Reads the catalogue.</summary>
public interface ICatalog
{
    /// <summary>The pages that are switched on, in the order of their ids, all from one load of the catalogue.</summary>
    ValueTask<CatalogPages> PagesAsync();

    /// <summary>A number that changes each time the hotel loads the catalogue again.</summary>
    ValueTask<int> RevisionAsync();
}

public sealed record CatalogPages(int Revision, IReadOnlyList<CatalogPageInfo> Pages);

/// <param name="Texts">The texts of the page in the order of their slots. An empty slot is an empty text.</param>
public sealed record CatalogPageInfo(int Id, int ParentId, string Caption, IReadOnlyList<string> Texts);
