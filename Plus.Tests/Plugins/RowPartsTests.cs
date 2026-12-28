using Plus.Plugin.Protocol;
using Xunit;

namespace Plus.Tests.Plugins;

public sealed class RowPartsTests
{
    private static PlayerDataRow Row(int player, int textLength) => new(0, player, true, [new(player, ""), new(0, new string('é', textLength))]);

    [Fact]
    public void RowsAreSplitIntoPartsThatStayUnderTheLimit()
    {
        var rows = Enumerable.Range(1, 100).Select(player => Row(player, 400)).ToArray();

        var parts = RowParts.Split(rows, 10_000).ToArray();

        Assert.True(parts.Length > 5);
        Assert.Equal(rows, parts.SelectMany(part => part));
        Assert.All(parts, part => Assert.InRange(WireCodec.Encode(new PlayerDataSave(1, true, 1, part)).Length, 1, 10_000));
    }

    [Fact]
    public void ARowThatIsLargerThanTheLimitGoesAlone()
    {
        var rows = new[] { Row(1, 10), Row(2, 9000), Row(3, 10) };

        var parts = RowParts.Split(rows, 4000).ToArray();

        Assert.Equal([[1], [2], [3]], parts.Select(part => part.Select(row => row.PlayerId).ToArray()));
    }

    [Fact]
    public void NoRowsGiveNoPart()
    {
        Assert.Empty(RowParts.Split([], 4000));
    }

    [Fact]
    public void TheSizeOfARowIsAtLeastItsBytesInAMessage()
    {
        var row = Row(7, 123);
        var alone = WireCodec.Encode(new PlayerDataSave(1, true, 1, [row])).Length - WireCodec.Encode(new PlayerDataSave(1, true, 1, [])).Length;

        Assert.InRange(RowParts.SizeOf(row), alone, alone + 16);
    }

    [Fact]
    public void TheSizeOfACataloguePageCountsThePermissionThatItNeeds()
    {
        var page = new CatalogPageRow(3, -1, "Staff", ["header"], new string('é', 300));
        var alone = WireCodec.Encode(new CatalogPart(1, false, [page])).Length - WireCodec.Encode(new CatalogPart(1, false, [])).Length;

        Assert.InRange(RowParts.SizeOf(page) - RowParts.SizeOf(page with { RequiredPermission = "" }), 600, 616);
        Assert.InRange(RowParts.SizeOf(page), alone, alone + 16);
    }
}
