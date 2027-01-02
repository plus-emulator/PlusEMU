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
        lock (_shownLock) {
            var load = CurrentCatalog;

            if (_shown is not { } shown || !ReferenceEquals(shown.Load, load)) {
                shown = (load, [.. load.Pages.Where(page => page.Enabled || page.Visible).OrderBy(page => page.Id)
                    .Select(page => new CatalogPageData(page.Id, page.ParentId, page.Caption ?? "", [.. page.Texts], page.RequiredPermission ?? "", page.Enabled, page.RequiredClubLevel))]);
                _shown = shown;
            }

            return (load.Revision, shown.Pages);
        }
    }

    public int CatalogRevision() => CurrentCatalog.Revision;

    private CatalogLoad CurrentCatalog => (Catalog ?? throw new HotelPartMissingException("catalogue")).CurrentLoad;

    public (string Text, bool HasBannedWord) FilterText(string text, int roomId)
    {
        if (WordFilter == null) {
            throw new HotelPartMissingException("word filter");
        }

        var filtered = RoomChatService.KeepTrailingSpaces(text, WordFilter.CheckMessage);

        if (roomId > 0 && Rooms != null && Rooms.TryGetRoom((uint)roomId, out var room)) {
            filtered = RoomChatService.KeepTrailingSpaces(filtered, room.GetFilter().CheckMessage);
        }

        return (filtered, WordFilter.CheckBannedWords(text));
    }

    public IReadOnlyList<(int PlayerId, string Text)> HideFor(string text, IReadOnlyList<int> playerIds)
    {
        if (WordFilter == null) {
            throw new HotelPartMissingException("word filter");
        }

        return [.. playerIds
            .Select(id => (PlayerId: id, Text: _clients.GetClientByUserId(id)?.GetHabbo()?.WordFilter.Hide(text) ?? text))
            .Where(shown => shown.Text != text)];
    }
}
