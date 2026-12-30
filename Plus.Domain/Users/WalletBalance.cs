namespace Plus.HabboHotel.Users;

internal readonly record struct WalletBalance(int Credits, List<KeyValuePair<int, int>> ChangedPoints)
{
    internal static WalletBalance? Apply(int credits, UserCurrencies currencies, int creditChange,
        IReadOnlyCollection<KeyValuePair<int, int>> pointChanges)
    {
        var balance = (long)credits + creditChange;

        if (balance is < 0 or > int.MaxValue) {
            return null;
        }

        var balances = new List<KeyValuePair<int, int>>(pointChanges.Count);

        foreach (var (type, change) in pointChanges) {
            var amount = (long)currencies[type] + change;

            if (amount is < 0 or > int.MaxValue) {
                return null;
            }

            balances.Add(new(type, (int)amount));
        }

        return new((int)balance, balances);
    }
}
