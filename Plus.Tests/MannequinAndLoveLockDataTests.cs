using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.Interactor;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.Inventory.Furniture;
using Xunit;

namespace Plus.Tests;

/// <summary>Both are stored as text with the char 5 as separator. Clients read a mannequin as a map and a love lock as a string array.</summary>
public sealed class MannequinAndLoveLockDataTests
{
    private const string Mannequin = "f\u0005.ch-210-1321.lg-285-92\u0005Summer";
    private const string Locked = "1\u0005Alice\u0005Bob\u0005hd-180-1\u0005hd-600-1\u000526/12/2026";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AMannequinSendsItsGenderFigureAndName(bool keepLegacy)
    {
        var data = FurniExtraData.Load(Definition(InteractionType.Mannequin), Mannequin, keepLegacy);

        Assert.Equal([("GENDER", "F"), ("FIGURE", "ch-210-1321.lg-285-92"), ("OUTFIT_NAME", "Summer")], Map(FurnitureDataSnapshot.Capture(data)));
        Assert.Equal(Mannequin, data.Serialize());
    }

    [Theory]
    [InlineData("")]
    [InlineData("0")]
    public void AMannequinWithoutAnOutfitWearsThePlainOne(string stored) =>
        Assert.Equal([("GENDER", "M"), ("FIGURE", "ch-210-1321.lg-285-92"), ("OUTFIT_NAME", "")],
            Map(FurnitureDataSnapshot.Capture(FurniExtraData.Load(Definition(InteractionType.Mannequin), stored, keepLegacy: true))));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ALockedLoveLockSendsTheCoupleAndTheDate(bool keepLegacy)
    {
        var data = FurniExtraData.Load(Definition(InteractionType.Lovelock), Locked, keepLegacy);

        Assert.Equal(["1", "Alice", "Bob", "hd-180-1", "hd-600-1", "26/12/2026"], Strings(FurnitureDataSnapshot.Capture(data)));
        Assert.Equal(Locked, data.Serialize());
    }

    [Theory]
    [InlineData("")]
    [InlineData("0")]
    public void AnOpenLoveLockSendsOnlyItsState(string stored) =>
        Assert.Equal(["0"], Strings(FurnitureDataSnapshot.Capture(FurniExtraData.Load(Definition(InteractionType.Lovelock), stored, keepLegacy: true))));

    [Fact]
    public void AStateUpdateKeepsTheData()
    {
        var mannequin = FurniExtraData.Load(Definition(InteractionType.Mannequin), Mannequin, keepLegacy: true);
        var lovelock = FurniExtraData.Load(Definition(InteractionType.Lovelock), Locked, keepLegacy: true);

        Assert.Equal(3, Map(FurnitureWireData.ForState(mannequin, Mannequin)).Length);
        Assert.Equal(6, Strings(FurnitureWireData.ForState(lovelock, Locked)).Length);
    }

    [Theory]
    [InlineData("hd-180-1.ch-1-1.lg-2-2", "ch-9-9.cc-8-8", "hd-180-1.ch-9-9.cc-8-8")]
    [InlineData("hd-180-1.hr-3-3.wa-4-4.ca-5-5.ea-6-6", "ch-9-9.lg-7-7", "hd-180-1.hr-3-3.ea-6-6.ch-9-9.lg-7-7")]
    [InlineData("hd-180-1.hr-3-3", "hd-99-9.hr-88-8.ch-9-9", "hd-180-1.hr-3-3.ch-9-9")]
    public void WearingAMannequinChangesAllClothesAndNothingElse(string look, string outfit, string expected) =>
        Assert.Equal(("M", expected), Worn(look, $"m\u0005{outfit}\u0005Summer"));

    [Theory]
    [InlineData("")]
    [InlineData("0")]
    public void AMannequinWithoutAnOutfitGivesThePlainOneItShows(string stored) =>
        Assert.Equal(("M", "hd-180-1.ch-210-1321.lg-285-92"), Worn("hd-180-1.ch-1-1", stored));

    private static (string Gender, string Figure)? Worn(string look, string stored)
    {
        FigureUpdateRequest? worn = null;
        var profiles = CatalogSnapshotTestSupport.Proxy<IUserProfileService>((method, args) =>
        {
            Assert.Equal(nameof(IUserProfileService.ApplyMannequin), method);
            worn = (FigureUpdateRequest)args[1]!;

            return null;
        });
        var (client, _) = HabbiconTestSupport.Client(new Habbo { Id = 7, Look = look, Gender = "M" });
        var item = new Item { Id = 5, Definition = Definition(InteractionType.Mannequin), ExtraData = FurniExtraData.Load(Definition(InteractionType.Mannequin), stored, keepLegacy: true) };

        new InteractorMannequin(profiles).OnTrigger(client, item, 0, false);

        return worn is { } request ? (request.Gender.ToUpperInvariant(), request.Figure) : null;
    }

    private static (string, string)[] Map(FurnitureDataSnapshot data) => [.. Assert.IsType<FurnitureDataSnapshot.Map>(data).Values.Select(pair => (pair.Key, pair.Value))];

    private static string[] Strings(FurnitureDataSnapshot data) => [.. Assert.IsType<FurnitureDataSnapshot.Strings>(data).Values];

    private static ItemDefinition Definition(InteractionType type) => new()
    {
        Type = ItemType.Floor,
        ItemName = "furni",
        PublicName = "furni",
        InteractionName = "furni",
        InteractionType = type,
        Width = 1,
        Length = 1,
        VendingIds = [],
        AdjustableHeights = []
    };
}
