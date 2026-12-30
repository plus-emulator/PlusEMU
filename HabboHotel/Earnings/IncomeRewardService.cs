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
        using var connection = database.Connection();
        var rewards = IncomeRewardStore.Pending(connection, userId);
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

            var credits = habbo.Credits;
            var duckets = habbo.Duckets;
            var paid = MarketplaceCommit.Guard(habbo, () => PayStored(habbo, category), false);

            if (category is null or IncomeRewardCategory.Marketplace) {
                paid |= PaySold(habbo);
            }

            if (habbo.Credits != credits) {
                habbo.Client?.Send(new CreditBalanceComposer(habbo.Credits));
            }

            if (habbo.Duckets != duckets) {
                habbo.Client?.Send(new HabboActivityPointNotificationComposer(habbo.Duckets, habbo.Duckets - duckets, ActivityPointType.Duckets));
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

    private bool PayStored(Habbo habbo, IncomeRewardCategory? category)
    {
        using var connection = database.Connection();
        connection.Open();
        using var transaction = connection.BeginTransaction();
        var userId = habbo.Id;
        var rewards = IncomeRewardStore.LockRewards(connection, transaction, userId, category);

        if (rewards == null) {
            return false;
        }

        var credits = rewards.Where(reward => reward.Type == (byte)IncomeRewardType.Credits).Sum(reward => (long)reward.Amount);
        var duckets = rewards.Where(reward => reward.Type == (byte)IncomeRewardType.Duckets).Sum(reward => (long)reward.Amount);

        // A reward the wallet cannot hold stays in the vault.
        if (rewards.Length == 0 || credits > int.MaxValue || duckets > int.MaxValue ||
            CreditBalance.AddToBalance(habbo.Credits, (int)credits) is not { } newCredits || CreditBalance.AddToBalance(habbo.Duckets, (int)duckets) is not { } newDuckets) {
            transaction.Rollback();

            return false;
        }

        IncomeRewardStore.Pay(connection, transaction, userId, category,
            credits: credits > 0 ? newCredits : null, duckets: duckets > 0 ? newDuckets : null);
        MarketplaceCommit.Complete(database, connection, transaction, userId, "income");
        habbo.Credits = newCredits;
        habbo.Duckets = newDuckets;

        return true;
    }
}
