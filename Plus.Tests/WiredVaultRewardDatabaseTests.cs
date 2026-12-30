using Dapper;
using MySqlConnector;
using Plus.Database;
using Plus.HabboHotel.Catalog.Marketplace;
using Plus.HabboHotel.Earnings;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.Wired.Chests;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.Inventory.Furniture;
using Xunit;

namespace Plus.Tests;

// Users 1 (alice) and 2 (bob) start with 100 credits each. Item 204 is a credit furni of 10 credits that alice owns.
public sealed class WiredVaultRewardDatabaseTests
{
    private const uint Coins = 101, Furni = 100;

    [WiredChestLogDatabaseTheory]
    [InlineData(IncomeRewardCategory.Games)]
    [InlineData(IncomeRewardCategory.Agency)]
    public void ARewardMovesTheCreditsFromTheChestToTheVaultRowOfItsCategory(IncomeRewardCategory category)
    {
        using var hotel = new Hotel(coins: 20);

        var result = hotel.Store.Transfer(hotel.Reward(2, 5) with { VaultCategory = category });

        Assert.True(result.Succeeded);
        Assert.Equal(100, result.Credits);
        Assert.Equal(new WiredChestFigures(1, 0, 0, 0, 5), result.Figures);
        Assert.Equal(100, hotel.Wallet(2));
        Assert.Equal(15, hotel.ChestCoins());
        Assert.Equal(new IncomeReward(category, IncomeRewardType.Credits, 5), Assert.Single(hotel.Vault(hotel.Database).Pending(2)));
        Assert.Empty(hotel.Vault(hotel.Database).Pending(1));
        var log = Assert.Single(hotel.Store.ReadLog(WiredChestLogQuery.Chest(42, Coins, 25, 1)).Rows);
        Assert.Equal((WiredChestLogType.Wired, 2, 5, 0), (log.Type, log.UserId, log.WithdrawCoins, log.DepositCoins));
    }

    [WiredChestLogDatabaseFact]
    public void AVaultRewardNeverWritesTheWallet()
    {
        using var hotel = new Hotel(coins: 20);

        // The balance of the request can be older than the stored one.
        Assert.True(hotel.Store.Transfer(hotel.Reward(2, 5) with { LiveCredits = 40 }).Succeeded);

        Assert.Equal(100, hotel.Wallet(2));
    }

    [WiredChestLogDatabaseTheory]
    [InlineData("user_income_rewards", "INSERT")]
    [InlineData("wired_chests", "UPDATE")]
    [InlineData("wired_chest_transaction_entries", "INSERT")]
    public void AFailedWriteKeepsBothSidesAndTheRetryPaysOnce(string table, string operation)
    {
        using var hotel = new Hotel(coins: 20);
        var request = hotel.Reward(2, 5);
        hotel.Sql($"CREATE TRIGGER forced_failure BEFORE {operation} ON {table} FOR EACH ROW SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT='forced failure'");

        Assert.Throws<MySqlException>(() => hotel.Store.Transfer(request));
        Assert.Equal((20, 0), (hotel.ChestCoins(), hotel.VaultCredits(2)));
        Assert.Equal(0, hotel.Number("SELECT COUNT(*) FROM wired_chest_transactions"));

        hotel.Sql("DROP TRIGGER forced_failure");
        Assert.True(hotel.Store.Transfer(request).Succeeded);
        Assert.True(hotel.Store.Transfer(request).Replayed);
        Assert.Equal((15, 5), (hotel.ChestCoins(), hotel.VaultCredits(2)));
    }

    [WiredChestLogDatabaseFact]
    public void ACommitWhoseAnswerIsLostCountsOnceAndARolledBackOnePaysNothing()
    {
        using var hotel = new Hotel(coins: 20);
        var lost = hotel.Reward(2, 5);

        Assert.True(hotel.StoreOn(new MarketplaceCommitFaultDatabase(hotel.Database, true)).Transfer(lost).Succeeded);
        Assert.True(hotel.Store.Transfer(lost).Replayed);
        Assert.Equal((15, 5), (hotel.ChestCoins(), hotel.VaultCredits(2)));

        var rolledBack = hotel.Reward(2, 5);
        Assert.Throws<MarketplaceCommitFailedException>(() => hotel.StoreOn(new MarketplaceCommitFaultDatabase(hotel.Database, false)).Transfer(rolledBack));
        Assert.Equal((15, 5), (hotel.ChestCoins(), hotel.VaultCredits(2)));
        Assert.True(hotel.Store.Transfer(rolledBack).Succeeded);
        Assert.Equal((10, 10), (hotel.ChestCoins(), hotel.VaultCredits(2)));
    }

    [WiredChestLogDatabaseFact]
    public async Task ConcurrentRewardsNeverPayMoreThanTheChestHolds()
    {
        using var hotel = new Hotel(coins: 45);

        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(index => Task.Run(() => hotel.Store.Transfer(hotel.Reward(index % 2 + 1, 10)))));

        Assert.Equal(4, results.Count(result => result.Succeeded));
        Assert.All(results.Where(result => !result.Succeeded), result => Assert.Equal(WiredChestFailure.FundsGone, result.Failure));
        Assert.Equal((5, 40), (hotel.ChestCoins(), hotel.VaultCredits(1) + hotel.VaultCredits(2)));
        Assert.Equal((100, 100), (hotel.Wallet(1), hotel.Wallet(2)));
    }

    [WiredChestLogDatabaseFact]
    public async Task ConcurrentRetriesOfOneRewardPayOnce()
    {
        using var hotel = new Hotel(coins: 45);
        var request = hotel.Reward(2, 10);

        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Task.Run(() => hotel.Store.Transfer(request))));

        Assert.All(results, result => Assert.True(result.Succeeded));
        Assert.Single(results, result => !result.Replayed);
        Assert.Equal((35, 10), (hotel.ChestCoins(), hotel.VaultCredits(2)));
    }

    [WiredChestLogDatabaseFact]
    public async Task RewardsThatArriveDuringClaimsAreAllPaidOnce()
    {
        using var hotel = new Hotel(coins: 60);
        var habbo = new Habbo { Id = 2, Username = "bob", Credits = 100 };
        var vault = hotel.Vault(hotel.Database);

        var rewards = Task.Run(() =>
        {
            for (var index = 0; index < 60; index++) {
                Assert.True(hotel.Store.Transfer(hotel.Reward(2, 1)).Succeeded);
            }
        });
        var claims = Enumerable.Range(0, 3).Select(_ => Task.Run(() =>
        {
            while (!rewards.IsCompleted) {
                vault.Claim(habbo, IncomeRewardCategory.Games);
            }
        })).ToArray();
        await Task.WhenAll([rewards, .. claims]);
        vault.Claim(habbo, null);

        Assert.Equal((160, 160), (habbo.Credits, hotel.Wallet(2)));
        Assert.Equal((0, 0), (hotel.ChestCoins(), hotel.VaultCredits(2)));
        Assert.False(vault.Claim(habbo, null));
    }

    [WiredChestLogDatabaseFact]
    public void AFullWalletStillEarnsAndKeepsTheRewardUntilItFits()
    {
        using var hotel = new Hotel(coins: 20);
        hotel.Sql("UPDATE users SET credits=2147483645 WHERE id=2");
        var habbo = new Habbo { Id = 2, Username = "bob", Credits = 2147483645 };
        var vault = hotel.Vault(hotel.Database);

        Assert.True(hotel.Store.Transfer(hotel.Reward(2, 5) with { LiveCredits = habbo.Credits }).Succeeded);
        Assert.False(vault.Claim(habbo, IncomeRewardCategory.Games));
        Assert.Equal((2147483645, 2147483645, 5), (habbo.Credits, hotel.Wallet(2), hotel.VaultCredits(2)));

        habbo.Credits = 100;
        Assert.True(vault.Claim(habbo, IncomeRewardCategory.Games));
        Assert.False(vault.Claim(habbo, IncomeRewardCategory.Games));
        Assert.Equal((105, 105, 0), (habbo.Credits, hotel.Wallet(2), hotel.VaultCredits(2)));
    }

    [WiredChestLogDatabaseFact]
    public void AVaultRowThatCannotHoldTheRewardRefusesItAndLosesNothing()
    {
        using var hotel = new Hotel(coins: 20);
        hotel.Sql("INSERT INTO user_income_rewards VALUES (2,11,1,2147483645)");

        Assert.Equal(WiredChestFailure.ExceedsCapacity, hotel.Store.Transfer(hotel.Reward(2, 5)).Failure);

        Assert.Equal((20, 2147483645), (hotel.ChestCoins(), hotel.VaultCredits(2)));
        Assert.Equal(0, hotel.Number("SELECT COUNT(*) FROM wired_chest_transactions"));
        Assert.True(hotel.Store.Transfer(hotel.Reward(2, 2)).Succeeded);
        Assert.Equal((18, int.MaxValue), (hotel.ChestCoins(), hotel.VaultCredits(2)));
    }

    [WiredChestLogDatabaseFact]
    public void ANegativeVaultBalanceCannotConsumePartOfAChestReward()
    {
        using var hotel = new Hotel(coins: 20);
        hotel.Sql("INSERT INTO user_income_rewards VALUES (2,11,1,-3)");

        var result = hotel.Store.Transfer(hotel.Reward(2, 10));

        Assert.Equal(WiredChestFailure.ExceedsCapacity, result.Failure);
        Assert.Equal((20, -3, 100), (hotel.ChestCoins(), hotel.VaultCredits(2), hotel.Wallet(2)));
        Assert.Equal(0, hotel.Number("SELECT COUNT(*) FROM wired_chest_transactions"));
    }

    [WiredChestLogDatabaseFact]
    public void AClaimWhoseCommitAnswerIsLostIsPaidOnceAndARolledBackOneKeepsTheReward()
    {
        using var hotel = new Hotel(coins: 20);
        var habbo = new Habbo { Id = 2, Username = "bob", Credits = 100 };
        Assert.True(hotel.Store.Transfer(hotel.Reward(2, 5)).Succeeded);

        Assert.False(hotel.Vault(new MarketplaceCommitFaultDatabase(hotel.Database, false)).Claim(habbo, IncomeRewardCategory.Games));
        Assert.Equal((100, 100, 5), (habbo.Credits, hotel.Wallet(2), hotel.VaultCredits(2)));

        Assert.True(hotel.Vault(new MarketplaceCommitFaultDatabase(hotel.Database, true)).Claim(habbo, IncomeRewardCategory.Games));
        Assert.Equal((105, 105, 0), (habbo.Credits, hotel.Wallet(2), hotel.VaultCredits(2)));
        Assert.False(hotel.Vault(hotel.Database).Claim(habbo, IncomeRewardCategory.Games));
    }

    [WiredChestLogDatabaseFact]
    public void AClaimWithAnUnknownOutcomeClosesTheWalletInsteadOfSavingAnOldBalance()
    {
        using var hotel = new Hotel(coins: 20);
        var habbo = new Habbo { Id = 2, Username = "bob", Credits = 100 };
        Assert.True(hotel.Store.Transfer(hotel.Reward(2, 5)).Succeeded);

        Assert.Throws<MarketplaceOutcomeUnknownException>(() => hotel.Vault(new MarketplaceCommitFaultDatabase(hotel.Database, true, false)).Claim(habbo, IncomeRewardCategory.Games));

        Assert.True(habbo.WalletClosed);
        Assert.Equal((105, 0), (hotel.Wallet(2), hotel.VaultCredits(2)));
    }

    [WiredChestLogDatabaseFact]
    public void AnOwnersWithdrawalPaysTheWalletAndNotTheVault()
    {
        using var hotel = new Hotel(coins: 20);

        var result = hotel.Store.Transfer(hotel.Fixture.Request(1, Coins) with { Reward = [new(20)] });

        Assert.Equal((true, 120), (result.Succeeded, result.Credits));
        Assert.Equal((120, 0, 0), (hotel.Wallet(1), hotel.ChestCoins(), hotel.VaultCredits(1)));
    }

    [WiredChestLogDatabaseTheory]
    [InlineData(5, 3, 5, 8)]
    [InlineData(0, 0, 0, 10)]
    [InlineData(13, 3, 13, 0)]
    public void CreditsPaidIntoAFullChestGoToTheVaultOfTheChestOwner(int capacity, int stored, int kept, int overflow)
    {
        using var hotel = new Hotel(coins: stored, owner: 2);
        hotel.Capacity(Coins, capacity);

        var result = hotel.Store.Transfer(hotel.Payment(1, Coins, 204));

        Assert.True(result.Succeeded);
        Assert.Equal(new WiredChestFigures(1, 0, 10, 0, 0), result.Figures);
        Assert.Equal((kept, overflow), (hotel.ChestCoins(), hotel.VaultCredits(2, IncomeRewardCategory.WiredChest)));
        Assert.Equal((100, 100, 0), (hotel.Wallet(1), hotel.Wallet(2), hotel.VaultCredits(1)));
        Assert.Equal(0, hotel.Number("SELECT COUNT(*) FROM items WHERE id=204"));
        Assert.Equal(overflow == 0 ? [] : [(2, overflow, 0)], result.Overflow.Select(entry => (entry.OwnerId, entry.Coins, entry.Items.Length)));

        // The log shows the whole payment and then what left the chest again, so its sum is the chest balance.
        var log = hotel.Store.ReadLog(WiredChestLogQuery.Chest(42, Coins, 25, 1)).Rows;
        Assert.Equal((WiredChestLogType.ContractPayment, 1, 10, 0), (log[^1].Type, log[^1].UserId, log[^1].DepositCoins, log[^1].WithdrawCoins));
        Assert.Equal(overflow == 0 ? 1 : 2, log.Length);
        Assert.Equal(kept - stored, log.Sum(row => row.DepositCoins - row.WithdrawCoins));

        if (overflow > 0) {
            Assert.Equal((WiredChestLogType.AutoWithdraw, 2, 0, overflow), (log[0].Type, log[0].UserId, log[0].DepositCoins, log[0].WithdrawCoins));
        }
    }

    [WiredChestLogDatabaseFact]
    public void FurniPaidIntoAFullChestGoToTheInventoryOfTheChestOwner()
    {
        using var hotel = new Hotel(owner: 2);
        hotel.Sql("INSERT INTO items(id,user_id,room_id,base_item,extra_data) VALUES (205,1,0,1,'')");
        hotel.Capacity(Furni, 1);

        var result = hotel.Store.Transfer(hotel.Payment(1, Furni, 201, 205));

        Assert.True(result.Succeeded);
        Assert.Equal(new uint[] { 201, 205 }, result.Removed.Order());
        Assert.Equal(1, hotel.Number("SELECT COUNT(*) FROM items WHERE id IN (201,205) AND chest_item_id=100 AND user_id=0"));
        Assert.Equal(1, hotel.Number("SELECT COUNT(*) FROM items WHERE id IN (201,205) AND chest_item_id IS NULL AND user_id=2 AND room_id=0"));
        var overflow = Assert.Single(result.Overflow);
        Assert.Equal((2, 0), (overflow.OwnerId, overflow.Coins));
        var item = Assert.Single(overflow.Items);
        Assert.Equal((2u, 2L), (item.OwnerId, hotel.Number($"SELECT user_id FROM items WHERE id={item.Id}")));
        var log = hotel.Store.ReadLog(WiredChestLogQuery.Chest(42, Furni, 25, 1)).Rows;
        Assert.Equal((WiredChestLogType.AutoWithdraw, 2, 1, 0), (log[0].Type, log[0].UserId, log[0].WithdrawFurni, log[0].DepositFurni));
        Assert.Equal((WiredChestLogType.ContractPayment, 1, 0, 2), (log[1].Type, log[1].UserId, log[1].WithdrawFurni, log[1].DepositFurni));
    }

    [WiredChestLogDatabaseFact]
    public void AnOwnerWhoPaysTheirOwnFullChestKeepsTheValue()
    {
        using var hotel = new Hotel();
        hotel.Capacity(Coins, 0);
        hotel.Capacity(Furni, 0);

        var result = hotel.Store.Transfer(hotel.Payment(1, Coins, 201, 204) with { ChestIds = [Furni, Coins] });

        Assert.True(result.Succeeded);
        Assert.Equal((1L, 10), (hotel.Number("SELECT user_id FROM items WHERE id=201"), hotel.VaultCredits(1, IncomeRewardCategory.WiredChest)));
        var overflow = Assert.Single(result.Overflow);
        Assert.Equal((1, 10, 201u), (overflow.OwnerId, overflow.Coins, Assert.Single(overflow.Items).Id));
    }

    [WiredChestLogDatabaseFact]
    public void AnOverflowTheOwnersVaultCannotHoldRefusesTheWholePayment()
    {
        using var hotel = new Hotel(owner: 2);
        hotel.Capacity(Coins, 0);
        hotel.Sql("INSERT INTO user_income_rewards VALUES (2,12,1,2147483645)");

        Assert.Equal(WiredChestFailure.ExceedsCapacity, hotel.Store.Transfer(hotel.Payment(1, Coins, 204)).Failure);

        Assert.Equal(1, hotel.Number("SELECT user_id FROM items WHERE id=204"));
        Assert.Equal((0, 2147483645), (hotel.ChestCoins(), hotel.VaultCredits(2, IncomeRewardCategory.WiredChest)));
        Assert.Equal(0, hotel.Number("SELECT COUNT(*) FROM wired_chest_transactions"));
    }

    [WiredChestLogDatabaseTheory]
    [InlineData(Coins, 204)]
    [InlineData(Furni, 201)]
    public void AFullChestWithoutAnOwnerRefusesThePayment(uint chest, uint payment)
    {
        using var hotel = new Hotel(owner: 0);
        hotel.Capacity(chest, 0);

        Assert.Equal(WiredChestFailure.ChestFull, hotel.Store.Transfer(hotel.Payment(1, chest, payment)).Failure);

        Assert.Equal((1L, 0), (hotel.Number($"SELECT user_id FROM items WHERE id={payment}"), hotel.ChestCoins()));
        Assert.Equal(0, hotel.Number("SELECT COUNT(*) FROM wired_chest_transactions"));
    }

    [WiredChestLogDatabaseFact]
    public void AUsersOwnDepositStillNeedsRoomInTheChest()
    {
        using var hotel = new Hotel();
        hotel.Capacity(Coins, 5);

        Assert.Equal(WiredChestFailure.ChestFull, hotel.Store.Transfer(hotel.Payment(1, Coins, 204) with { Wired = false, LogType = WiredChestLogType.Manual }).Failure);

        Assert.Equal((1L, 0), (hotel.Number("SELECT user_id FROM items WHERE id=204"), hotel.ChestCoins()));
    }

    [WiredChestLogDatabaseFact]
    public async Task OwnersWhoPayEachOthersFullChestsAtOnceDoNotBlockEachOther()
    {
        using var hotel = new Hotel();
        hotel.Fixture.Chest(102, 2, WiredChestKind.Coins);
        hotel.Fixture.Enable(102);
        hotel.Capacity(Coins, 0);
        hotel.Capacity(102, 0);

        for (var round = 0; round < 20; round++) {
            hotel.Sql($"INSERT INTO items(id,user_id,room_id,base_item,extra_data) VALUES ({300 + round},1,0,2,''),({400 + round},2,0,2,'')");
            using var start = new Barrier(2);
            var results = await Task.WhenAll(
                Task.Run(() => { start.SignalAndWait(); return hotel.Store.Transfer(hotel.Payment(1, 102, (uint)(300 + round))); }),
                Task.Run(() => { start.SignalAndWait(); return hotel.Store.Transfer(hotel.Payment(2, Coins, (uint)(400 + round))); }));
            Assert.All(results, result => Assert.True(result.Succeeded));
        }

        Assert.Equal((200, 200), (hotel.VaultCredits(1, IncomeRewardCategory.WiredChest), hotel.VaultCredits(2, IncomeRewardCategory.WiredChest)));
    }

    private sealed class Hotel : IDisposable
    {
        private readonly TestWiredDefinitions _definitions = new(() => new()
        {
            [1] = new() { Id = 1, SpriteId = 44, AllowTrade = true, Type = ItemType.Floor },
            [2] = new() { Id = 2, ItemName = "CF_10_coin_gold", AllowTrade = true, Type = ItemType.Floor, InteractionType = InteractionType.Exchange, BehaviourData = 10 }
        });

        public WiredChestDatabaseTests.Fixture Fixture { get; } = new();
        public DatabaseWiredChestStore Store { get; }
        public IDatabase Database => Fixture.Database;

        public Hotel(int coins = 0, uint owner = 1)
        {
            Store = StoreOn(Database);
            Fixture.Chest(Furni, owner, WiredChestKind.Furni);
            Fixture.Chest(Coins, owner, WiredChestKind.Coins);
            Fixture.Enable(Furni);
            Fixture.Enable(Coins);
            Sql($"UPDATE wired_chests SET coins={coins} WHERE item_id={Coins}; INSERT INTO items(id,user_id,room_id,base_item,extra_data) VALUES (204,1,0,2,'')");
        }

        public DatabaseWiredChestStore StoreOn(IDatabase database) => new(database, _definitions);
        public IncomeRewardService Vault(IDatabase database) => new(database, new NoSales());
        public WiredChestTransfer Reward(int user, int amount) => Fixture.Request(user, Coins) with
        { Wired = true, Reward = [new(amount)], VaultCategory = IncomeRewardCategory.Games, LogType = WiredChestLogType.Wired };
        public WiredChestTransfer Payment(int user, uint chest, params uint[] items) => Fixture.Request(user, chest) with
        { Wired = true, PaymentIds = items, LogType = WiredChestLogType.ContractPayment };
        public void Capacity(uint chest, int capacity) => Sql($"UPDATE wired_chests SET settings=JSON_SET(settings,'$.Capacity',{capacity}) WHERE item_id={chest}");
        public int Wallet(int user) => (int)Number($"SELECT credits FROM users WHERE id={user}");
        public int ChestCoins() => (int)Number($"SELECT coins FROM wired_chests WHERE item_id={Coins}");
        public int VaultCredits(int user, IncomeRewardCategory category = IncomeRewardCategory.Games) =>
            (int)Number($"SELECT COALESCE(SUM(amount),0) FROM user_income_rewards WHERE user_id={user} AND reward_type=1 AND category={(byte)category}");
        public void Sql(string sql) => Fixture.Connection.Execute(sql);
        public long Number(string sql) => Fixture.Connection.ExecuteScalar<long>(sql);
        public void Dispose() => Fixture.Dispose();
    }

    private sealed class NoSales : IMarketplaceOfferStore
    {
        public bool ListFurni(MarketplaceListing listing) => throw new NotSupportedException();
        public bool ListFurni(IReadOnlyList<MarketplaceListing> listings) => throw new NotSupportedException();
        public int? ClaimSold(int userId, Func<int, int?> balanceAfter) => null;
        public long SoldCredits(int userId) => 0;
    }
}

public sealed class WiredChestLogDatabaseTheoryAttribute : TheoryAttribute
{
    public WiredChestLogDatabaseTheoryAttribute()
    {
        if (WiredChestLogDatabaseFactAttribute.ServerConnection == null) {
            Skip = "Set WIRED_CHEST_DATABASE or ROOM_COMPONENT_DATABASE to a disposable loopback MariaDB server.";
        }
    }
}
