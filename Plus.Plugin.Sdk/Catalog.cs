namespace Plus.Plugin;

/// <summary>Reads the catalogue.</summary>
public interface ICatalog
{
    /// <summary>The pages that are switched on and the pages that are switched off but visible, in the order of their ids, all from one load of the catalogue.</summary>
    ValueTask<CatalogPages> PagesAsync();

    /// <summary>A number that changes each time the hotel loads the catalogue again.</summary>
    ValueTask<int> RevisionAsync();
}

public sealed record CatalogPages(int Revision, IReadOnlyList<CatalogPageInfo> Pages);

/// <summary>One page of the catalogue. It does not say whether the page is hidden.</summary>
/// <param name="ParentId">The id of the page above it, or -1 at the top. That page is not in the list when it is switched off and hidden.</param>
/// <param name="Texts">The texts of the page in the order of their slots. An empty slot is an empty text.</param>
/// <param name="RequiredPermission">The permission key that a player needs to open the page, or an empty text when the page needs none.</param>
/// <param name="IsSwitchedOn">False for a page that players see only as a folder in the menu. They cannot open it, but they can open pages below it.</param>
/// <param name="RequiredClubLevel">The club level that a player needs to open the page, or 0 when the page needs none.</param>
public sealed record CatalogPageInfo(int Id, int ParentId, string Caption, IReadOnlyList<string> Texts, string RequiredPermission = "", bool IsSwitchedOn = true, int RequiredClubLevel = 0);
