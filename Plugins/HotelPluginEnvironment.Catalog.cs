using Plus.HabboHotel.Catalog;
using Plus.HabboHotel.Rooms.Chat.Filter;

namespace Plus.Plugins;

// The catalogue and the word filter, as plugins read them.
internal sealed partial class HotelPluginEnvironment
{
    public ICatalogManager? Catalog { get; init; }
    public IWordFilterManager? WordFilter { get; init; }

    public (int Revision, CatalogPageData[] Pages) CatalogPages() => throw new NotImplementedException();

    public int CatalogRevision() => throw new NotImplementedException();

    public (string Text, bool HasBannedWord) FilterText(string text, int roomId) => throw new NotImplementedException();
}
