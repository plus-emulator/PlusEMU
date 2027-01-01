using System.Collections.Immutable;
using System.Data;
using System.Security.Cryptography;
using Dapper;
using Plus.Communication.Packets.Outgoing.Collectibles;
using Plus.Database;

namespace Plus.HabboHotel.Users.Collectibles;

internal sealed class CollectiblesHubStore(IDatabase database, TimeProvider clock) : IDisposable
{
    private readonly IDbConnection _connection = database.Connection();

    private const string ProductSelect = """
        SELECT product_code AS ProductCode, collection_id AS CollectionId, product_type AS ProductType, item_type_id AS ItemTypeId, score AS Score,
            rarity AS Rarity, pet_figure AS PetFigure, figure_set_ids AS FigureSetIds
        FROM collectible_products ORDER BY sort_order, product_code
        """;

    private const string StoreOfferSelect = """
        SELECT o.product_code AS ProductCode, o.emerald_price AS EmeraldPrice, o.is_featured AS IsFeatured, o.is_limited AS IsLimited,
            o.mint_limit AS MintLimit, (SELECT COUNT(*) FROM user_collectibles c WHERE c.product_code = o.product_code) AS MintedCount,
            o.min_level AS MinLevel
        FROM collectible_shop_offers o WHERE o.enabled = 1
        """;

    private const string MintableSelect = """
        SELECT id AS Id, item_type AS ItemType, sprite_id AS SpriteId, product_code AS ProductCode, emerald_price AS EmeraldPrice, starts_at AS StartsAt,
            ends_at AS EndsAt, region_locked AS RegionLocked, limited_edition AS LimitedEdition
        FROM collectible_mintable_items WHERE enabled = 1 AND (ends_at IS NULL OR ends_at > @now)
        """;

    internal string WalletAddress(int userId) => CollectorWallet(_connection, null, userId).Address;

    internal (int Score, int Highest, int Level)? CollectorScore(int userId, string wallet)
    {
        if (FindWallet(_connection, null, userId, wallet) is not { } owned) {
            return null;
        }

        var book = Book(_connection, null, owned.Address);
        var score = book.Score;

        if (score > owned.HighestScore) {
            _connection.Execute("UPDATE collectible_wallets SET highest_score = GREATEST(highest_score, @score) WHERE address = @address",
                new { score, address = owned.Address });
        }

        return (score, Math.Max(score, owned.HighestScore), book.Level);
    }

    internal CollectorBook? Collections(int userId, string wallet) =>
        FindWallet(_connection, null, userId, wallet) is { } owned ? Book(_connection, null, owned.Address) : null;

    internal ImmutableArray<(NftStoreOffer Offer, CollectibleProduct Product)> StoreOffers()
    {
        var products = Products(_connection, null);
        var offers = _connection.Query<NftStoreOffer>(StoreOfferSelect + " ORDER BY o.sort_order, o.product_code");

        return [.. offers.Select(offer => (offer, products[offer.ProductCode].Product))];
    }

    internal ImmutableArray<MintableItem> MintableItems() =>
        [.. _connection.Query<MintableItem>(MintableSelect + " ORDER BY id", new { now = clock.GetUtcNow().UtcDateTime })];

    internal (string Address, ImmutableArray<(NftRewardClaim Claim, CollectibleProduct Product)> Claims) RewardClaims(int userId, string wallet)
    {
        if (FindWallet(_connection, null, userId, wallet) is not { } collector) {
            return (wallet, []);
        }

        var products = Products(_connection, null);
        var claims = ReachableClaims(_connection, null, collector.Address, Book(_connection, null, collector.Address).Level);

        return (collector.Address, [.. claims.Select(claim => (claim, products[claim.ProductCode].Product))]);
    }

    internal int ClaimRewards(int userId)
    {
        _connection.Open();
        using var transaction = _connection.BeginTransaction();
        var collector = CollectorWallet(_connection, transaction, userId, forUpdate: true);
        var open = ReachableClaims(_connection, transaction, collector.Address, Book(_connection, transaction, collector.Address).Level)
            .Where(claim => claim.Open).ToList();

        // A claim grants all remaining copies.
        foreach (var claim in open) {
            _connection.Execute("""
                INSERT INTO user_collectible_reward_claims (wallet_address, claim_id, claimed_amount) VALUES (@address, @claimId, @limit)
                ON DUPLICATE KEY UPDATE claimed_amount = @limit
                """, new { address = collector.Address, claimId = claim.ClaimId, limit = claim.ClaimLimit }, transaction);

            for (var i = claim.Claimed; i < claim.ClaimLimit; i++) {
                Grant(_connection, transaction, collector.Address, claim.ProductCode, "reward_claim");
            }
        }

        transaction.Commit();

        return open.Count;
    }

    internal bool TryClaimSetPrize(int userId, string collectionId, string wallet, SetPrize prize)
    {
        _connection.Open();
        using var transaction = _connection.BeginTransaction();

        if (FindWallet(_connection, transaction, userId, wallet, forUpdate: true) is not { } owned) {
            return false;
        }

        var book = Book(_connection, transaction, owned.Address);

        if (book.Sets.FirstOrDefault(set => set.Id == collectionId) is not { } set || !book.CanClaim(set, prize, clock.GetUtcNow())) {
            return false;
        }

        _connection.Execute("INSERT INTO user_collectible_collection_claims (wallet_address, collection_id, kind) VALUES (@address, @setId, @kind)",
            new { address = owned.Address, setId = set.Id, kind = prize == SetPrize.Bonus ? "bonus" : "reward" }, transaction);
        Grant(_connection, transaction, owned.Address, set.Prize(prize)!.ProductCode, prize == SetPrize.Bonus ? "collection_bonus" : "collection_reward");
        transaction.Commit();

        return true;
    }

    internal Purchase BeginPurchase()
    {
        _connection.Open();

        return new Purchase(_connection, _connection.BeginTransaction());
    }

    internal sealed class Purchase(IDbConnection connection, IDbTransaction transaction) : IDisposable
    {
        internal string? LockWallet(int userId, string wallet) =>
            FindWallet(connection, transaction, userId, wallet, forUpdate: true)?.Address;

        internal NftStoreOffer? LockOffer(string productCode, string address)
        {
            var offer = connection.QuerySingleOrDefault<NftStoreOffer>(StoreOfferSelect + " AND o.product_code = @productCode FOR UPDATE", new { productCode }, transaction);

            // A locking count includes sales committed while this buyer waited.
            if (offer is null || offer.MintLimit >= 0 && connection.ExecuteScalar<long>(
                    "SELECT COUNT(*) FROM user_collectibles WHERE product_code = @productCode LOCK IN SHARE MODE", new { productCode }, transaction) >= offer.MintLimit) {
                return null;
            }

            if (offer.MinLevel > 0 && Book(connection, transaction, address).Level < offer.MinLevel) {
                return null;
            }

            return offer;
        }

        internal MintableItem? FindMintable(DateTime now, string type, int spriteId) =>
            connection.QuerySingleOrDefault<MintableItem>(
                MintableSelect + " AND item_type = @type AND sprite_id = @spriteId AND (starts_at IS NULL OR starts_at <= @now)",
                new { now, type, spriteId }, transaction);

        internal void SaveEmeralds(int userId, int balance)
        {
            UserCurrencyStore.Get(connection, userId, ActivityPointType.Emerald, transaction, forUpdate: true);
            UserCurrencyStore.Set(connection, userId, ActivityPointType.Emerald, balance, transaction);
        }

        internal bool ConsumeItem(uint id, int userId) =>
            connection.Execute("DELETE FROM items WHERE id = @id AND user_id = @userId AND room_id = 0", new { id, userId }, transaction) == 1;

        internal void Commit(string address, string productCode, string source)
        {
            Grant(connection, transaction, address, productCode, source);
            transaction.Commit();
        }

        public void Dispose() => transaction.Dispose();
    }

    public void Dispose() => _connection.Dispose();

    // The product lock keeps serial numbers unique across wallets.
    private static void Grant(IDbConnection connection, IDbTransaction transaction, string wallet, string productCode, string source)
    {
        connection.ExecuteScalar<string>("SELECT product_code FROM collectible_products WHERE product_code = @productCode FOR UPDATE", new { productCode }, transaction);
        connection.Execute("""
            INSERT INTO user_collectibles (wallet_address, product_code, serial_number, source)
            SELECT @wallet, @productCode, COALESCE(MAX(serial_number), 0) + 1, @source FROM user_collectibles WHERE product_code = @productCode
            """, new { wallet, productCode, source }, transaction);
    }

    // Old linked wallets may still exist. Only the Collector Wallet is valid.
    private static WalletRow? FindWallet(IDbConnection connection, IDbTransaction? transaction, int userId, string address, bool forUpdate = false) =>
        connection.QuerySingleOrDefault<WalletRow>(
            "SELECT address AS Address, highest_score AS HighestScore FROM collectible_wallets " +
            "WHERE address = @address AND user_id = @userId AND is_collector = 1" + (forUpdate ? " FOR UPDATE" : ""), new { address, userId }, transaction);

    // A concurrent request may have already created the wallet.
    private static WalletRow CollectorWallet(IDbConnection connection, IDbTransaction? transaction, int userId, bool forUpdate = false)
    {
        const string select = "SELECT address AS Address, highest_score AS HighestScore " +
            "FROM collectible_wallets WHERE user_id = @userId AND is_collector = 1";
        var lockClause = forUpdate ? " FOR UPDATE" : "";

        if (connection.QuerySingleOrDefault<WalletRow>(select + lockClause, new { userId }, transaction) is { } wallet) {
            return wallet;
        }

        connection.Execute("INSERT IGNORE INTO collectible_wallets (address, user_id, is_collector) VALUES (@address, @userId, 1)",
            new { address = "0x" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(20)), userId }, transaction);

        return connection.QuerySingle<WalletRow>(select + lockClause, new { userId }, transaction);
    }

    private static Dictionary<string, ProductRow> Products(IDbConnection connection, IDbTransaction? transaction) =>
        connection.Query<ProductRow>(ProductSelect, transaction: transaction).ToDictionary(row => row.ProductCode);

    private static CollectorBook Book(IDbConnection connection, IDbTransaction? transaction, string wallet)
    {
        var products = Products(connection, transaction);
        var sets = connection.Query<SetRow>("""
            SELECT id AS Id, name AS Name, boost_score AS BoostScore, bonus_product_code AS BonusProductCode, reward_product_code AS RewardProductCode,
                released_at AS ReleasedAt, snapshot_at AS SnapshotAt
            FROM collectible_collections WHERE enabled = 1 ORDER BY sort_order, id
            """, transaction: transaction)
            .Select(row => new CollectibleSet(row.Id, row.Name, row.BoostScore,
                [.. products.Values.Where(product => product.CollectionId == row.Id).Select(product => product.Product)],
                Prize(row.BonusProductCode), Prize(row.RewardProductCode), row.ReleasedAt, row.SnapshotAt));
        var levels = connection.Query<CollectorLevel>("SELECT level AS Level, min_score AS MinScore FROM collectible_levels", transaction: transaction);
        var owned = connection.Query<(string ProductCode, long Count)>(
            "SELECT product_code, COUNT(*) FROM user_collectibles WHERE wallet_address = @wallet GROUP BY product_code", new { wallet }, transaction);
        var claimed = connection.Query<(string SetId, string Kind)>(
            "SELECT collection_id, kind FROM user_collectible_collection_claims WHERE wallet_address = @wallet", new { wallet }, transaction);

        return new CollectorBook([.. sets], products.ToDictionary(pair => pair.Key, pair => pair.Value.Product), [.. levels],
            owned.ToDictionary(row => row.ProductCode, row => (int)row.Count),
            claimed.Select(row => (row.SetId, row.Kind == "bonus" ? SetPrize.Bonus : SetPrize.Reward)).ToHashSet());

        CollectibleProduct? Prize(string? productCode) => productCode != null && products.TryGetValue(productCode, out var row) ? row.Product : null;
    }

    private List<NftRewardClaim> ReachableClaims(IDbConnection connection, IDbTransaction? transaction, string wallet, int level) =>
        connection.Query<NftRewardClaim>("""
            SELECT r.claim_id AS ClaimId, r.product_code AS ProductCode, r.set_id AS SetId, r.set_name AS SetName, r.claim_limit AS ClaimLimit,
                r.valid_from AS ValidFrom, r.valid_to AS ValidTo, r.created_at AS CreatedAt, r.updated_at AS UpdatedAt,
                CAST(COALESCE(u.claimed_amount, 0) AS SIGNED) AS Claimed
            FROM collectible_reward_claims r
            LEFT JOIN user_collectible_reward_claims u ON u.claim_id = r.claim_id AND u.wallet_address = @wallet
            WHERE r.valid_from <= @now AND r.valid_to > @now AND r.min_level <= @level
            ORDER BY r.claim_id
            """, new { wallet, level, now = clock.GetUtcNow().UtcDateTime }, transaction).ToList();

    private sealed record WalletRow(string Address, int HighestScore);

    private sealed record SetRow(string Id, string Name, int BoostScore, string? BonusProductCode, string? RewardProductCode,
        DateTimeOffset? ReleasedAt, DateTimeOffset? SnapshotAt);

    private sealed record ProductRow(string ProductCode, string? CollectionId, short ProductType, string ItemTypeId, int Score, string Rarity, string PetFigure,
        string FigureSetIds)
    {
        public CollectibleProduct Product { get; } = new(ProductCode, ProductType, ItemTypeId, Score, Rarity, PetFigure,
            [.. FigureSetIds.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(int.Parse)]);
    }
}
