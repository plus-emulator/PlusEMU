using System.Data;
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
    public IReadOnlyList<IncomeReward> Pending(int userId) => throw new NotImplementedException();

    public bool Claim(Habbo habbo, IncomeRewardCategory? category) => throw new NotImplementedException();
}

/// <summary>Writes earnings into the vault inside the caller's transaction.</summary>
public static class IncomeRewardStore
{
    public static void Add(IDbConnection connection, IDbTransaction? transaction, int userId, IncomeRewardCategory category, IncomeRewardType type, int amount) =>
        throw new NotImplementedException();
}
