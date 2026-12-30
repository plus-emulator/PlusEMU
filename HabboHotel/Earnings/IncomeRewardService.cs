using Plus.Communication.Packets.Outgoing.Inventory.Purse;
using Plus.Communication.Packets.Outgoing.Notifications;
using Plus.Database;
using Plus.HabboHotel.Catalog.Marketplace;
using Plus.HabboHotel.Users;

namespace Plus.HabboHotel.Earnings;

public interface IIncomeRewardService
{
    /// <summary>What the user can claim now, one entry per category and type.</summary>
    IReadOnlyList<IncomeReward> Pending(int userId);

    /// <summary>Pays one category, or every category when <paramref name="category"/> is null. False when nothing was paid.</summary>
    bool Claim(Habbo habbo, IncomeRewardCategory? category);
}

public sealed class IncomeRewardService(IDatabase database, IMarketplaceOfferStore marketplace) : IIncomeRewardService
{
    public IReadOnlyList<IncomeReward> Pending(int userId)
    {
        var rewards = IncomeRewardStore.Pending(database, userId);
        var sold = marketplace.SoldCredits(userId);

        // Sold offers stay in the marketplace table until they are claimed.
        if (sold > 0) {
            rewards.Add(new(IncomeRewardCategory.Marketplace, IncomeRewardType.Credits, (int)Math.Min(int.MaxValue, sold)));
        }

        return rewards;
    }

    public bool Claim(Habbo habbo, IncomeRewardCategory? category)
    {
        lock (habbo.WalletSync) {
            if (habbo.WalletClosed) {
                return false;
            }

            var before = new IncomeBalance(habbo.Credits, habbo.Duckets);
            var balance = MarketplaceCommit.Guard(habbo, () => IncomeRewardStore.Claim(database, habbo.Id, category, before), null);
            var paid = balance.HasValue;

            if (balance is { } updated) {
                habbo.Credits = updated.Credits;
                habbo.Duckets = updated.Duckets;
            }

            if (category is null or IncomeRewardCategory.Marketplace) {
                paid |= PaySold(habbo);
            }

            if (habbo.Credits != before.Credits) {
                habbo.Client?.Send(new CreditBalanceComposer(habbo.Credits));
            }

            if (habbo.Duckets != before.Duckets) {
                habbo.Client?.Send(new HabboActivityPointNotificationComposer(habbo.Duckets, habbo.Duckets - before.Duckets, ActivityPointType.Duckets));
            }

            return paid;
        }
    }

    private bool PaySold(Habbo habbo)
    {
        // The store commits the claim only if the wallet can hold the total, so no sale is removed without being paid.
        if (MarketplaceCommit.Guard(habbo, () => marketplace.ClaimSold(habbo.Id, owed => CreditBalance.AddToBalance(habbo.Credits, owed)), null) is not { } credits) {
            return false;
        }

        habbo.Credits = credits;

        return true;
    }
}
