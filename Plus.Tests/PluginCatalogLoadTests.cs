using System.Data;
using Microsoft.Extensions.Logging.Abstractions;
using Plus.Database;
using Plus.HabboHotel.Catalog;
using Xunit;

namespace Plus.Tests;

public sealed class PluginCatalogLoadTests
{
    [Fact]
    public async Task ThePagesAndTheRevisionOfALoadArePublishedAsOneValue()
    {
        CatalogManager manager = null!;
        CatalogLoad? first = null;
        var caption = "first";
        var seenDuringTheSecondLoad = new List<CatalogLoad>();
        var database = new Database(sql =>
        {
            if (first != null) {
                seenDuringTheSecondLoad.Add(manager.CurrentLoad);
            }

            return sql.Contains("FROM `catalog_pages`", StringComparison.Ordinal) ? OnePage(caption) : new DataTable();
        });
        manager = new CatalogManager(null!, null!, null!, database, NullLogger<CatalogManager>.Instance, null!);

        await manager.Start();
        first = manager.CurrentLoad;
        Assert.Same(first, manager.CurrentLoad);
        caption = "second";
        await manager.Start();
        var second = manager.CurrentLoad;

        Assert.NotEmpty(seenDuringTheSecondLoad);
        Assert.All(seenDuringTheSecondLoad, seen => Assert.Same(first, seen));
        Assert.Equal((1, "first"), (first.Revision, Assert.Single(first.Pages).Caption));
        Assert.Equal((2, "second"), (second.Revision, Assert.Single(second.Pages).Caption));
        Assert.Equal((2, "second"), (manager.Revision, Assert.Single(manager.Pages).Caption));
    }

    private static DataTable OnePage(string caption)
    {
        var table = new DataTable();
        table.Columns.Add("id", typeof(int));
        table.Columns.Add("ParentId", typeof(int));
        table.Columns.Add("caption", typeof(string));
        table.Columns.Add("enabled", typeof(bool));
        table.Rows.Add(1, -1, caption, true);

        return table;
    }

    private sealed class Database(Func<string, DataTable> read) : IDatabase
    {
        public bool IsConnected() => true;

        public IDbConnection Connection() => new PlacedFurniRoomTests.NoOpConnection(read);
    }
}
