namespace Plus.HabboHotel.Users;

// Habbo's activity point types (the points types catalog offers and the purse use). Any type >= 0 is valid.
public static class ActivityPointType
{
    public const int Duckets = 0;
    public const int Diamonds = 5;
    public const int Gotw = 103;
    public const int Emerald = 1001;

    public static bool IsValid(int type) => type >= 0;
}

// A user's activity point balances by type; a type the user never had is 0. Credits are not activity points.
public sealed class UserCurrencies
{
    private readonly Dictionary<int, int> _amounts = new();

    public int this[int type]
    {
        get
        {
            lock (_amounts) {
                return _amounts.GetValueOrDefault(type);
            }
        }
        set
        {
            if (!ActivityPointType.IsValid(type)) {
                throw new ArgumentOutOfRangeException(nameof(type));
            }

            lock (_amounts) {
                _amounts[type] = value;
            }
        }
    }

    // Every type the user holds a row for, plus the given types, ordered by type.
    public IReadOnlyList<KeyValuePair<int, int>> Snapshot(params int[] alwaysInclude)
    {
        lock (_amounts) {
            return _amounts.Keys.Concat(alwaysInclude).Distinct().Order()
                .Select(type => new KeyValuePair<int, int>(type, _amounts.GetValueOrDefault(type))).ToArray();
        }
    }

    public void Load(IEnumerable<KeyValuePair<int, int>> amounts)
    {
        lock (_amounts) {
            _amounts.Clear();

            foreach (var (type, amount) in amounts) {
                _amounts[type] = amount;
            }
        }
    }
}
