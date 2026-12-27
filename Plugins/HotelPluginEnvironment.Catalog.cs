using Plus.HabboHotel.Catalog;
using Plus.HabboHotel.Rooms.Chat;
using Plus.HabboHotel.Rooms.Chat.Filter;

namespace Plus.Plugins;

// The catalogue and the word filter, as plugins read them.
internal sealed partial class HotelPluginEnvironment
{
    public ICatalogManager? Catalog { get; init; }
    public IWordFilterManager? WordFilter { get; init; }

    public (int Revision, CatalogPageData[] Pages) CatalogPages()
    {
        if (Catalog == null) {
            return (0, []);
        }

        while (true) {
            var revision = Catalog.Revision;
            var pages = Catalog.Pages.Where(page => page.Enabled).OrderBy(page => page.Id)
                .Select(page => new CatalogPageData(page.Id, page.ParentId, page.Caption ?? "", [.. page.Texts])).ToArray();

            // After a load in between, the pages and the revision may not belong together.
            if (Catalog.Revision == revision) {
                return (revision, pages);
            }
        }
    }

    public int CatalogRevision() => Catalog?.Revision ?? 0;

    public (string Text, bool HasBannedWord) FilterText(string text, int roomId)
    {
        if (WordFilter == null) {
            return (text, false);
        }

        var filtered = RoomChatService.KeepTrailingSpaces(text, WordFilter.CheckMessage);

        if (roomId > 0 && Rooms != null && Rooms.TryGetRoom((uint)roomId, out var room)) {
            filtered = RoomChatService.KeepTrailingSpaces(filtered, room.GetFilter().CheckMessage);
        }

        return (filtered, WordFilter.CheckBannedWords(text));
    }
}
