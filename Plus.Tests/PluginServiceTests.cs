using System.Reflection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Plus.Database;
using Plus.HabboHotel.Catalog;
using Plus.HabboHotel.Rooms.Chat.Filter;
using Plus.Plugins;
using Xunit;

namespace Plus.Tests;

public sealed class PluginServiceTests
{
    [Fact]
    public void PluginsReadTheCatalogueAndTheWordFilterOfTheHotel()
    {
        List<CatalogPage> pages = [new() { Id = 31, ParentId = -1, Caption = "Of this hotel", Enabled = true }];
        var catalog = CatalogSnapshotTestSupport.Proxy<ICatalogManager>((method, _) => method switch
        {
            "get_Revision" => 17,
            "get_Pages" => pages,
            "get_CurrentLoad" => new CatalogLoad(17, pages),
            _ => throw new InvalidOperationException(method),
        });
        var filter = new WordFilterManager(CatalogSnapshotTestSupport.Proxy<IDatabase>((method, _) => throw new InvalidOperationException(method)));
        Field(typeof(WordFilterManager), "_filteredWords").SetValue(filter, new List<WordFilter> { new("hotelword", "replaced", true, true) });

        var service = new PluginService(Options.Create(new PluginOptions { Enabled = false }), null!, TestGameClientManager.Empty, TestRoomSettings.Empty,
            TestLanguageManager.RoomItems, NullLoggerFactory.Instance, TimeProvider.System, new GamePlugins(), null!, null!, null!, null!, null!, null!, null!,
            null!, null!, null!, null!, catalog: catalog, wordFilter: filter);

        var manager = Field(typeof(PluginService), "_manager").GetValue(service)!;
        var environment = (IPluginEnvironment)Field(typeof(PluginManager), "_environment").GetValue(manager)!;
        var (revision, shown) = environment.CatalogPages();

        Assert.Equal((17, 31, "Of this hotel"), (revision, Assert.Single(shown).Id, shown[0].Caption));
        Assert.Equal(("a replaced day", true), environment.FilterText("a hotelword day", 0));
    }

    private static FieldInfo Field(Type type, string name) => type.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!;
}
