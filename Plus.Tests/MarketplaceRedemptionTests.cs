using System.Data;
using System.Reflection;
using Plus.Communication.Flash;
using Plus.Communication.Packets.Outgoing;
using Plus.HabboHotel.Catalog.Marketplace;
using Plus.HabboHotel.Earnings;
using Plus.HabboHotel.Users;
using Xunit;

namespace Plus.Tests;

[Collection("Group purchase")]
public class MarketplaceRedemptionTests
{
    [Fact]
    public void SoldOffersArePaidOnceAndDuplicateRedeemsPayNothing()
    {
        var store = new SoldStore(25, 5);
        var (client, sent) = Seller(new Habbo { Id = 7, Username = "seller", Credits = 1000 });

        Redeem(store).Claim(client.GetHabbo(), IncomeRewardCategory.Marketplace);
        Redeem(store).Claim(client.GetHabbo(), IncomeRewardCategory.Marketplace);

        Assert.Equal(1030, client.GetHabbo().Credits);
        Assert.Single(sent, message => message.Header == ServerPacketHeader.CreditBalanceComposer);
        Assert.Empty(store.Sold);
    }

    [Fact]
    public void CapacityExceededLeavesTheSalesQueuedAndTheWalletUntouched()
    {
        var store = new SoldStore(25);
        var (client, sent) = Seller(new Habbo { Id = 7, Username = "seller", Credits = int.MaxValue - 10 });

        Redeem(store).Claim(client.GetHabbo(), IncomeRewardCategory.Marketplace);

        Assert.Equal(int.MaxValue - 10, client.GetHabbo().Credits);
        Assert.Empty(sent);
        Assert.Single(store.Sold);
    }

    [Fact]
    public void ClosedWalletLeavesTheSalesQueuedForTheNextLogin()
    {
        var store = new SoldStore(25);
        var habbo = new Habbo { Id = 7, Username = "seller", Credits = 1000 };
        typeof(Habbo).GetField("_disconnected", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(habbo, true);
        var (client, sent) = Seller(habbo);

        Redeem(store).Claim(client.GetHabbo(), IncomeRewardCategory.Marketplace);

        Assert.Equal(1000, client.GetHabbo().Credits);
        Assert.Empty(sent);
        Assert.Single(store.Sold);
    }

    [Fact]
    public void RealStoreCommitsTheSellerCreditsWithTheClaimedSales()
    {
        var database = new GroupManagementTests.RecordingDatabase { OfferRows = Sold(10u, 25, 11u, 5) };
        var (client, sent) = Seller(new Habbo { Id = 7, Username = "seller", Credits = 1000 });

        Redeem(new MarketplaceOfferStore(database)).Claim(client.GetHabbo(), IncomeRewardCategory.Marketplace);

        Assert.Equal(1030, client.GetHabbo().Credits);
        Assert.Equal(new[] { "commit", "dispose" }, database.Transactions);
        Assert.Equal(3, database.Writes.Count);
        Assert.Single(database.Writes, write => write.Sql.StartsWith("DELETE FROM `catalog_marketplace_offers`", StringComparison.Ordinal));
        AssertCreditsWritten(database, userId: 7, credits: 1030);
        Assert.Single(sent);
    }

    internal static void AssertCreditsWritten(GroupManagementTests.RecordingDatabase database, int userId, int credits)
    {
        var write = Assert.Single(database.Writes, write => write.Sql.StartsWith("UPDATE users SET credits", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(userId, write.Parameters.Values);
        Assert.Contains(credits, write.Parameters.Values);
    }

    [Fact]
    public void RealStoreRollsBackWhenTheWalletCannotHoldTheTotal()
    {
        var database = new GroupManagementTests.RecordingDatabase { OfferRows = Sold(10u, 25) };
        var (client, sent) = Seller(new Habbo { Id = 7, Username = "seller", Credits = int.MaxValue - 10 });

        Redeem(new MarketplaceOfferStore(database)).Claim(client.GetHabbo(), IncomeRewardCategory.Marketplace);

        Assert.Equal(int.MaxValue - 10, client.GetHabbo().Credits);
        Assert.Contains("rollback", database.Transactions);
        Assert.DoesNotContain("commit", database.Transactions);
        Assert.Empty(database.Writes);
        Assert.Empty(sent);
    }

    private static (FlashGameClient Client, List<(uint Header, byte[] Body)> Sent) Seller(Habbo habbo)
    {
        var (client, sent) = HabbiconTestSupport.Client(habbo);
        habbo.Client = client;

        return (client, sent);
    }

    private static IncomeRewardService Redeem(IMarketplaceOfferStore store) => new(new GroupManagementTests.RecordingDatabase(), store);

    private static DataTable Sold(params object[] values)
    {
        var table = new DataTable();
        table.Columns.Add("OfferId", typeof(uint));
        table.Columns.Add("AskingPrice", typeof(int));

        for (var i = 0; i < values.Length; i += 2) {
            table.Rows.Add(values[i], values[i + 1]);
        }

        return table;
    }

    private sealed class SoldStore(params int[] prices) : IMarketplaceOfferStore
    {
        public List<int> Sold { get; } = prices.ToList();

        public bool ListFurni(MarketplaceListing listing) => throw new NotSupportedException();
        public bool ListFurni(IReadOnlyList<MarketplaceListing> listings) => throw new NotSupportedException();

        public long SoldCredits(int userId) => Sold.Sum();

        public int? ClaimSold(int userId, Func<int, int?> balanceAfter)
        {
            if (Sold.Count == 0 || balanceAfter(Sold.Sum()) is not { } credits) {
                return null;
            }

            Sold.Clear();

            return credits;
        }
    }
}
