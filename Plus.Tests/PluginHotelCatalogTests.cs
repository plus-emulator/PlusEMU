using Microsoft.Extensions.Logging.Abstractions;
using Plus.HabboHotel.Catalog;
using Plus.Plugins;
using Xunit;

namespace Plus.Tests;

// The hotel side of the catalogue that plugins read.
public sealed class PluginHotelCatalogTests
{
    private int _revision = 3;
    private List<CatalogPage> _pages = [];
    private Action? _afterRead;
    private Action? _afterRevisionRead;
    private CatalogLoad? _published;

    private IPluginEnvironment Hotel() =>
        new HotelPluginEnvironment(null!, TestGameClientManager.Empty, TestRoomSettings.Empty, TestLanguageManager.RoomItems, NullLoggerFactory.Instance)
        {
            Catalog = CatalogSnapshotTestSupport.Proxy<ICatalogManager>((method, _) =>
            {
                switch (method) {
                    case "get_Revision":
                        var revision = _revision;
                        var reload = _afterRevisionRead;
                        _afterRevisionRead = null;
                        reload?.Invoke();

                        return revision;
                    case "get_Pages":
                        return ReadPages();
                    case "get_CurrentLoad":
                        return _published ?? new CatalogLoad(_revision, ReadPages());
                    default:
                        throw new InvalidOperationException(method);
                }
            }),
        };

    private List<CatalogPage> ReadPages()
    {
        var load = _pages;
        var then = _afterRead;
        _afterRead = null;
        then?.Invoke();

        return load;
    }

    private static CatalogPage Page(int id, int parentId, string? caption, params string[] texts) =>
        new() { Id = id, ParentId = parentId, Caption = caption, Texts = [.. texts], Enabled = true, Visible = true };

    private static string Show((int Revision, CatalogPageData[] Pages) catalogue) =>
        $"{catalogue.Revision}:" + string.Join(';', catalogue.Pages.Select(page => $"{page.Id}/{page.ParentId}/{page.Caption}[{string.Join('|', page.Texts)}]"));

    [Fact]
    public void EveryPageThatIsSwitchedOnOrVisibleComesInTheOrderOfTheIds()
    {
        var hidden = Page(12, 3, "Hidden");
        hidden.Visible = false;
        var ranked = Page(11, -1, "Ranked");
        ranked.RequiredPermission = "catalog.staff";
        var off = Page(4, -1, "Off", "secret");
        off.Enabled = false;
        off.Visible = false;
        var folder = Page(7, -1, "Folder");
        folder.Enabled = false;
        _pages = [hidden, Page(9, 3, "Chairs", "header", "", "teaser"), off, ranked, folder, Page(5, -1, null), Page(3, -1, "Furni")];
        var hotel = Hotel();

        Assert.Equal("3:3/-1/Furni[];5/-1/[];7/-1/Folder[];9/3/Chairs[header||teaser];11/-1/Ranked[];12/3/Hidden[]", Show(hotel.CatalogPages()));
        Assert.Equal(3, hotel.CatalogRevision());

        _revision = 4;
        _pages = [Page(20, -1, "New")];

        Assert.Equal(4, hotel.CatalogRevision());
        Assert.Equal("4:20/-1/New[]", Show(hotel.CatalogPages()));
    }

    [Fact]
    public void AFolderThatPlayersSeeButCannotOpenHasItsParentNameTextsAndPermission()
    {
        var folder = Page(7, 3, "Colours", "header", "", "teaser");
        folder.Enabled = false;
        folder.RequiredPermission = "catalog.staff";
        _pages = [Page(9, 7, "Red"), folder, Page(3, -1, "Furni")];

        var catalogue = Hotel().CatalogPages();

        Assert.Equal("3:3/-1/Furni[];7/3/Colours[header||teaser];9/7/Red[]", Show(catalogue));
        Assert.Equal("catalog.staff", catalogue.Pages.Single(page => page.Id == 7).RequiredPermission);
    }

    [Fact]
    public void APageSaysWhichPermissionAPlayerNeedsToOpenIt()
    {
        var staff = Page(3, -1, "Staff");
        staff.RequiredPermission = "catalog.staff";
        var empty = Page(5, -1, "Empty");
        empty.RequiredPermission = "";
        _pages = [staff, empty, Page(7, -1, "Furni")];

        var pages = Hotel().CatalogPages().Pages;

        Assert.Equal([(3, "catalog.staff"), (5, ""), (7, "")], pages.Select(page => (page.Id, page.RequiredPermission)));
    }

    [Fact]
    public void APageSaysWhetherItIsSwitchedOnAndWhichClubLevelItNeeds()
    {
        var off = Page(5, -1, "Off", "header");
        off.Enabled = false;
        var club = Page(7, -1, "Club");
        club.RequiredClubLevel = 1;
        var both = Page(9, 7, "Both");
        both.Enabled = false;
        both.RequiredClubLevel = 2;
        both.RequiredPermission = "catalog.staff";
        _pages = [Page(3, -1, "Furni"), off, club, both];

        var pages = Hotel().CatalogPages().Pages;

        Assert.Equal(
            [(3, true, 0, ""), (5, false, 0, ""), (7, true, 1, ""), (9, false, 2, "catalog.staff")],
            pages.Select(page => (page.Id, page.IsSwitchedOn, page.RequiredClubLevel, page.RequiredPermission)));
    }

    [Fact]
    public void APageThatIsGivenWithoutASwitchOrAClubLevelIsOnAndNeedsNoClub()
    {
        var page = new CatalogPageData(3, -1, "Furni", []);

        Assert.Equal((true, 0), (page.IsSwitchedOn, page.RequiredClubLevel));
    }

    [Fact]
    public void ACatalogueThatIsLoadedAgainDuringAReadGivesPagesWithTheirOwnRevision()
    {
        _pages = [Page(1, -1, "first"), Page(2, -1, "first")];
        _afterRead = () =>
        {
            _pages = [Page(1, -1, "second"), Page(2, -1, "second")];
            _revision = 4;
        };

        var answer = Show(Hotel().CatalogPages());

        Assert.Contains(answer, new[] { "3:1/-1/first[];2/-1/first[]", "4:1/-1/second[];2/-1/second[]" });
    }

    [Fact]
    public void ACatalogueThatIsLoadedAgainWhenItsRevisionIsReadGivesPagesWithTheirOwnRevision()
    {
        _pages = [Page(1, -1, "first"), Page(2, -1, "first")];
        _afterRevisionRead = () =>
        {
            _pages = [Page(1, -1, "second"), Page(2, -1, "second")];
            _revision = 4;
        };

        var answer = Show(Hotel().CatalogPages());

        Assert.Contains(answer, new[] { "3:1/-1/first[];2/-1/first[]", "4:1/-1/second[];2/-1/second[]" });
    }

    [Fact]
    public void ThePagesOfALoadThatIsNotPublishedYetNeverComeUnderTheOldRevision()
    {
        // A load is under way: its pages are in place, its revision is not.
        _published = new(3, [Page(1, -1, "first")]);
        _pages = [Page(1, -1, "second")];
        var hotel = Hotel();

        Assert.Equal("3:1/-1/first[]", Show(hotel.CatalogPages()));
        Assert.Equal(3, hotel.CatalogRevision());
    }
}
