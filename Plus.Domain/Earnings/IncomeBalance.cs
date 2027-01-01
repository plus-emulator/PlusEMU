using Plus.HabboHotel.Catalog.Marketplace;

namespace Plus.HabboHotel.Earnings;

internal readonly record struct IncomeBalance(int Credits, int Duckets)
{
    internal IncomeBalance? Apply(IEnumerable<(byte Type, int Amount)> rewards)
    {
        long credits = 0;
        long duckets = 0;

        foreach (var (type, amount) in rewards) {
            if (amount <= 0) {
                return null;
            }

            switch ((IncomeRewardType)type) {
                case IncomeRewardType.Credits:
                    credits += amount;

                    break;
                case IncomeRewardType.Duckets:
                    duckets += amount;

                    break;
                default:
                    return null;
            }
        }

        // A claim must fit in both balances or all rewards stay in the vault.
        if (credits == 0 && duckets == 0 || credits > int.MaxValue || duckets > int.MaxValue ||
            CreditBalance.AddToBalance(Credits, (int)credits) is not { } newCredits ||
            CreditBalance.AddToBalance(Duckets, (int)duckets) is not { } newDuckets) {
            return null;
        }

        return new(newCredits, newDuckets);
    }
}
