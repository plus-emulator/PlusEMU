using Plus.HabboHotel.Catalog;
using Plus.HabboHotel.Rooms.Chat;
using Plus.HabboHotel.Rooms.Chat.Filter;

namespace Plus.Plugins;

// The catalogue and the word filter, as plugins read them.
internal sealed partial class HotelPluginEnvironment
{
    private readonly Lock _shownLock = new();
    // The pages as plugins read them, kept until the next load.
    private (CatalogLoad Load, CatalogPageData[] Pages)? _shown;

    public ICatalogManager? Catalog { get; init; }
    public IWordFilterManager? WordFilter { get; init; }

    public (int Revision, CatalogPageData[] Pages) CatalogPages()
    {
        if (Catalog == null) {
            return (0, []);
        }

        lock (_shownLock) {
            var load = Catalog.CurrentLoad;

            if (_shown is not { } shown || !ReferenceEquals(shown.Load, load)) {
                shown = (load, [.. load.Pages.Where(page => page.Enabled).OrderBy(page => page.Id)
                    .Select(page => new CatalogPageData(page.Id, page.ParentId, page.Caption ?? "", [.. page.Texts]))]);
                _shown = shown;
            }

            return (load.Revision, shown.Pages);
        }
    }

    public int CatalogRevision() => Catalog?.CurrentLoad.Revision ?? 0;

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
