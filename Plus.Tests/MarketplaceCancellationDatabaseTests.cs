using Dapper;
using MySqlConnector;
using Plus.Database;
using Plus.HabboHotel.Catalog.Marketplace;
using Plus.HabboHotel.Earnings;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.DataFormat;
using Plus.HabboHotel.Users.Inventory;
using Plus.HabboHotel.Users.Inventory.Furniture;
using Xunit;

namespace Plus.Tests;

public sealed class MarketplaceCancellationDatabaseTests
{
    [RecyclerDatabaseFact]
    public async Task TwoBuyersCannotReceiveTheSameOffer()
    {
        using var fixture = new Fixture();
        fixture.Connection.Execute("INSERT INTO users VALUES(9,1000)");
        using var start = new Barrier(2);
        var results = await Task.WhenAll(Task.Run(() => { start.SignalAndWait(); return fixture.Buy(); }),
            Task.Run(() => { start.SignalAndWait(); return fixture.Buy(buyerId: 9); }));
        Assert.Single(results, result => result.Offer != null);
        Assert.Single(results, result => result.Refusal == MarketplacePurchaseRefusal.Sold);
        Assert.Equal(1900, fixture.Connection.QuerySingle<int>("SELECT SUM(credits) FROM users WHERE id IN(8,9)"));
        Assert.Equal(1, fixture.Connection.QuerySingle<int>("SELECT COUNT(*) FROM items WHERE id=77 AND user_id IN(8,9)"));
        Assert.Equal(1, fixture.Connection.QuerySingle<int>("SELECT COUNT(*) FROM marketplace_sales"));
    }

    [RecyclerDatabaseFact]
    public void ListingRecoversBothCommittedAndRolledBackResponses()
    {
        foreach (var committed in new[] { true, false }) {
            using var fixture = new Fixture();
            fixture.Connection.Execute("CREATE TABLE room_music_playlist(player_id INT,disc_id INT); INSERT INTO items(id,base_item,user_id,room_id,extra_data) VALUES(88,10,7,0,'kept')");
            var store = new MarketplaceOfferStore(new MarketplaceCommitFaultDatabase(fixture.Source, committed));
            var listing = new MarketplaceListing(88, 10, 7, 99, 100, "chair", 42, "1", DateTimeOffset.UtcNow, "kept", 0, 0);

            if (committed) {
                Assert.True(store.ListFurni(listing));
                Assert.Equal(0, fixture.Connection.QuerySingle<int>("SELECT COUNT(*) FROM items WHERE id=88"));
            }
            else {
                Assert.Throws<MarketplaceCommitFailedException>(() => store.ListFurni(listing));
                Assert.Equal(1, fixture.Connection.QuerySingle<int>("SELECT COUNT(*) FROM items WHERE id=88"));
            }

            Assert.Equal(committed ? 1 : 0, fixture.Connection.QuerySingle<int>("SELECT COUNT(*) FROM catalog_marketplace_offers WHERE furni_id=88"));
        }
    }

    [RecyclerDatabaseFact]
    public void RedemptionRecoversBothCommittedAndRolledBackResponses()
    {
        foreach (var committed in new[] { true, false }) {
            using var fixture = new Fixture();
            fixture.Connection.Execute("UPDATE catalog_marketplace_offers SET state='2'");
            var store = new MarketplaceOfferStore(new MarketplaceCommitFaultDatabase(fixture.Source, committed));

            if (committed) {
                Assert.Equal(1099, store.ClaimSold(7, owed => 1000 + owed));
                Assert.Null(new MarketplaceOfferStore(fixture.Source).ClaimSold(7, owed => 1000 + owed));
            }
            else {
                Assert.Throws<MarketplaceCommitFailedException>(() => store.ClaimSold(7, owed => 1000 + owed));
            }

            Assert.Equal(committed ? 1099 : 0, fixture.Connection.QuerySingle<int>("SELECT credits FROM users WHERE id=7"));
            Assert.Equal(committed ? 0 : 1, fixture.Connection.QuerySingle<int>("SELECT COUNT(*) FROM catalog_marketplace_offers"));
        }
    }

    [RecyclerDatabaseFact]
    public void MigrationCanRepeatWithoutChangingSalesOrReceiptsAndNeedsNoTriggerRights()
    {
        using var fixture = new Fixture();
        Assert.NotNull(fixture.Buy().Offer);
        fixture.Connection.Execute(File.ReadAllText(HabbiconPacketTests.Repo("Database/Migrations/136_MarketplaceSales.sql")));
        Assert.Equal(1, fixture.Connection.QuerySingle<int>("SELECT COUNT(*) FROM marketplace_sales"));
        Assert.Equal(1, fixture.Connection.QuerySingle<int>("SELECT COUNT(*) FROM marketplace_operations"));
        Assert.Equal(0, fixture.Connection.QuerySingle<int>("SELECT COUNT(*) FROM information_schema.triggers WHERE trigger_schema=DATABASE()"));
    }

    [RecyclerDatabaseFact]
    public void OperationRecordsOlderThanADayAreRemovedWhenTheUserCompletesAnother()
    {
        using var fixture = new Fixture();
        var oldOwn = Guid.NewGuid();
        var recentOwn = Guid.NewGuid();
        var oldOther = Guid.NewGuid();
        fixture.Connection.Execute("""
            INSERT INTO marketplace_operations(operation_ref,user_id,kind,created_at) VALUES
            (@oldOwn,8,'buy',UTC_TIMESTAMP(6) - INTERVAL 2 DAY),(@recentOwn,8,'buy',UTC_TIMESTAMP(6) - INTERVAL 1 HOUR),
            (@oldOther,9,'buy',UTC_TIMESTAMP(6) - INTERVAL 2 DAY)
            """, new { oldOwn = oldOwn.ToString(), recentOwn = recentOwn.ToString(), oldOther = oldOther.ToString() });
        Assert.NotNull(fixture.Buy().Offer);
        var kept = fixture.Connection.Query<Guid>("SELECT operation_ref FROM marketplace_operations").ToHashSet();
        Assert.DoesNotContain(oldOwn, kept);
        Assert.Contains(recentOwn, kept);
        Assert.Contains(oldOther, kept);
        Assert.Equal(3, kept.Count);
    }

    [RecyclerDatabaseFact]
    public void AnOldSaleOfAReusedOfferIdDoesNotBlockTheNewPurchase()
    {
        using var fixture = new Fixture();
        fixture.Connection.Execute("""
            INSERT INTO marketplace_sales(offer_id,buyer_id,seller_id,furni_id,item_id,limited_number,limited_stack,item_type,sprite_id,total_price,seller_amount,sold_at)
            VALUES(1,9,7,70,10,0,0,1,42,5,4,'2030-01-01 00:00:00')
            """);
        Assert.NotNull(fixture.Buy().Offer);
        Assert.Equal(2, fixture.Connection.QuerySingle<int>("SELECT COUNT(*) FROM marketplace_sales WHERE offer_id=1"));
    }

    [RecyclerDatabaseFact]
    public void PurchaseStoresTheChargedLiveBalance()
    {
        using var fixture = new Fixture();
        var result = fixture.Buy(liveCredits: 1010);
        Assert.Equal(910, result.Offer!.BuyerCredits);
        Assert.Equal(910, fixture.Connection.QuerySingle<int>("SELECT credits FROM users WHERE id=8"));
        Assert.Equal(MarketplacePurchaseRefusal.Sold, fixture.Buy().Refusal);
    }

    [RecyclerDatabaseFact]
    public void PurchaseRecoversACommittedLostResponseWithoutAnotherCharge()
    {
        using var fixture = new Fixture();
        var result = fixture.Buy(new MarketplaceCommitFaultDatabase(fixture.Source, true));
        Assert.NotNull(result.Offer);
        Assert.Equal(900, fixture.Connection.QuerySingle<int>("SELECT credits FROM users WHERE id=8"));
        Assert.Equal(MarketplacePurchaseRefusal.Sold, fixture.Buy().Refusal);
        Assert.Equal(1, fixture.Connection.QuerySingle<int>("SELECT COUNT(*) FROM marketplace_operations"));
        Assert.Equal(1, fixture.Connection.QuerySingle<int>("SELECT COUNT(*) FROM items"));
    }

    [RecyclerDatabaseFact]
    public void PurchaseRecoversACommittedLostResponseOfAnyErrorType()
    {
        using var fixture = new Fixture();
        var result = fixture.Buy(new MarketplaceCommitFaultDatabase(fixture.Source, true, plainError: true));
        Assert.NotNull(result.Offer);
        Assert.Equal(900, fixture.Connection.QuerySingle<int>("SELECT credits FROM users WHERE id=8"));
        Assert.Equal(1, fixture.Connection.QuerySingle<int>("SELECT COUNT(*) FROM items"));
    }

    [RecyclerDatabaseFact]
    public void PurchaseRecoversARolledBackLostResponseWithoutDelivery()
    {
        using var fixture = new Fixture();
        Assert.Throws<MarketplaceCommitFailedException>(() => fixture.Buy(new MarketplaceCommitFaultDatabase(fixture.Source, false)));
        Assert.Equal(1000, fixture.Connection.QuerySingle<int>("SELECT credits FROM users WHERE id=8"));
        Assert.Equal("1", fixture.Connection.QuerySingle<string>("SELECT state FROM catalog_marketplace_offers"));
        Assert.Equal(0, fixture.Connection.QuerySingle<int>("SELECT COUNT(*) FROM items"));
        Assert.NotNull(fixture.Buy().Offer);
    }

    [RecyclerDatabaseFact]
    public void UnknownCommitClosesTheWalletInsteadOfSavingAStaleBalance()
    {
        using var fixture = new Fixture();
        var habbo = new Plus.HabboHotel.Users.Habbo { Id = 8, Credits = 1000 };
        Assert.Throws<MarketplaceOutcomeUnknownException>(() => MarketplaceCommit.Guard(habbo,
            () => fixture.Buy(new MarketplaceCommitFaultDatabase(fixture.Source, true, false))));
        Assert.True(habbo.CurrencyPersistenceUncertain);
        Assert.True(habbo.WalletClosed);
        Assert.Equal(900, fixture.Connection.QuerySingle<int>("SELECT credits FROM users WHERE id=8"));
        Assert.Equal(1, fixture.Connection.QuerySingle<int>("SELECT COUNT(*) FROM items"));
    }

    [RecyclerDatabaseFact]
    public async Task ARolledBackCancellationFailsAndKeepsTheOffer()
    {
        using var fixture = new Fixture();
        var definitions = CatalogSnapshotTestSupport.Proxy<IItemDataManager>((method, _) => method == "get_Items"
            ? new Dictionary<uint, ItemDefinition> { [10] = fixture.Definition } : throw new InvalidOperationException(method));
        var factory = CatalogSnapshotTestSupport.Proxy<IItemFactory>((method, _) => throw new InvalidOperationException(method));
        var manager = new MarketplaceManager(new MarketplaceCommitFaultDatabase(fixture.Source, false), definitions, factory, TimeProvider.System);
        var owner = new Plus.HabboHotel.Users.Habbo { Id = 7, Inventory = new InventoryComponent { Furniture = new FurnitureInventoryComponent([], []) } };

        Assert.False(await manager.TryCancelOffer(owner, 1));

        Assert.Null(owner.Inventory.Furniture.GetItem(77));
        Assert.Equal(1, fixture.Connection.QuerySingle<int>("SELECT COUNT(*) FROM catalog_marketplace_offers"));
    }

    [RecyclerDatabaseFact]
    public void ARolledBackRedemptionKeepsTheSalesQueued()
    {
        using var fixture = new Fixture();
        fixture.Connection.Execute("UPDATE catalog_marketplace_offers SET state='2'");
        var (client, sent) = HabbiconTestSupport.Client(new Plus.HabboHotel.Users.Habbo { Id = 7, Credits = 1000 });

        Assert.False(new IncomeRewardService(fixture.Source, new MarketplaceOfferStore(new MarketplaceCommitFaultDatabase(fixture.Source, false)))
            .Claim(client.GetHabbo(), IncomeRewardCategory.Marketplace));

        Assert.Equal(1000, client.GetHabbo().Credits);
        Assert.Empty(sent);
        Assert.Equal(1, fixture.Connection.QuerySingle<int>("SELECT COUNT(*) FROM catalog_marketplace_offers"));
    }

    [RecyclerDatabaseFact]
    public void CancellationRecoversACommittedLostResponse()
    {
        using var fixture = new Fixture();
        Assert.NotNull(fixture.Cancel(source: new MarketplaceCommitFaultDatabase(fixture.Source, true)));
        Assert.Null(fixture.Cancel());
        Assert.Equal(1, fixture.Connection.QuerySingle<int>("SELECT COUNT(*) FROM items"));
        Assert.Equal(1, fixture.Connection.QuerySingle<int>("SELECT COUNT(*) FROM marketplace_operations"));
    }

    [RecyclerDatabaseFact]
    public void CancellationPreservesIdentityAndContentsAndCannotRepeat()
    {
        using var fixture = new Fixture();
        var item = Assert.IsType<InventoryItem>(fixture.Cancel());
        Assert.Equal(77u, item.Id);
        Assert.Equal(7u, item.OwnerId);
        Assert.Equal("hello", fixture.Connection.ExecuteScalar<string>("SELECT extra_data FROM items WHERE id=77"));
        Assert.Equal((3, 10), fixture.Connection.QuerySingle<(int, int)>("SELECT limited_number,limited_stack FROM items WHERE id=77"));
        Assert.Null(fixture.Cancel());
        Assert.Equal(1, fixture.Connection.ExecuteScalar<int>("SELECT COUNT(*) FROM items"));
        Assert.Equal(0, fixture.Connection.ExecuteScalar<int>("SELECT COUNT(*) FROM catalog_marketplace_offers"));
    }

    [RecyclerDatabaseFact]
    public void SoldAndForeignOffersCannotBeReturned()
    {
        using var fixture = new Fixture();
        Assert.Null(fixture.Cancel(owner: 8));
        fixture.Connection.Execute("UPDATE catalog_marketplace_offers SET state='2'");
        Assert.Null(fixture.Cancel());
        Assert.Equal(0, fixture.Connection.ExecuteScalar<int>("SELECT COUNT(*) FROM items"));
        Assert.Equal(1, fixture.Connection.ExecuteScalar<int>("SELECT COUNT(*) FROM catalog_marketplace_offers"));
    }

    [RecyclerDatabaseFact]
    public async Task ConcurrentCancellationsReturnOnlyOneItem()
    {
        using var fixture = new Fixture();
        using var start = new Barrier(2);
        var results = await Task.WhenAll(Task.Run(() => { start.SignalAndWait(); return fixture.Cancel(); }),
            Task.Run(() => { start.SignalAndWait(); return fixture.Cancel(); }));
        Assert.Single(results, item => item is not null);
        Assert.Equal(1, fixture.Connection.ExecuteScalar<int>("SELECT COUNT(*) FROM items"));
    }

    [RecyclerDatabaseFact]
    public async Task PurchaseRacingCancellationHasExactlyOneRecipient()
    {
        using var fixture = new Fixture();
        using var start = new Barrier(2);
        InventoryItem? returned = null;
        MarketplacePurchaseResult? bought = null;
        await Task.WhenAll(Task.Run(() => { start.SignalAndWait(); returned = fixture.Cancel(); }),
            Task.Run(() => { start.SignalAndWait(); bought = fixture.Buy(); }));
        Assert.NotNull(bought);
        Assert.NotEqual(returned is not null, bought!.Offer is not null);
        Assert.Equal(1, fixture.Connection.ExecuteScalar<int>("SELECT COUNT(*) FROM items WHERE id=77"));
        var owner = fixture.Connection.ExecuteScalar<int>("SELECT user_id FROM items WHERE id=77");
        Assert.Equal(returned is null ? 8 : 7, owner);
        Assert.Equal(returned is null ? 900 : 1000, fixture.Connection.ExecuteScalar<int>("SELECT credits FROM users WHERE id=8"));
    }

    [RecyclerDatabaseFact]
    public void FailedRemovalOrPreparationLeavesOfferAndNoReturnedFurniture()
    {
        using var fixture = new Fixture();
        Assert.Throws<InvalidOperationException>(() => fixture.Store.Cancel(7, 1, _ => fixture.Definition,
            _ => throw new InvalidOperationException("Invalid furniture")));
        fixture.Connection.Execute("CREATE TRIGGER refuse_cancel BEFORE DELETE ON catalog_marketplace_offers FOR EACH ROW SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT='forced failure'");
        Assert.Throws<MySqlException>(() => fixture.Cancel());
        Assert.Equal(0, fixture.Connection.ExecuteScalar<int>("SELECT COUNT(*) FROM items"));
        Assert.Equal(1, fixture.Connection.ExecuteScalar<int>("SELECT COUNT(*) FROM catalog_marketplace_offers"));
    }

    [RecyclerDatabaseFact]
    public void ListingAGroupFurniKeepsItsGroupOnTheOffer()
    {
        using var fixture = new Fixture();
        fixture.Connection.Execute("CREATE TABLE room_music_playlist(player_id INT,disc_id INT); INSERT INTO items(id,base_item,user_id,room_id,extra_data) VALUES(88,10,7,0,'0'); INSERT INTO items_groups VALUES(88,5)");

        Assert.True(new MarketplaceOfferStore(fixture.Source).ListFurni(new MarketplaceListing(88, 10, 7, 99, 100, "gld_stool2", 42, "1", DateTimeOffset.UtcNow, "0", 0, 0, 5)));

        Assert.Equal(5, fixture.Connection.QuerySingle<int>("SELECT group_id FROM catalog_marketplace_offers WHERE furni_id=88"));
    }

    [RecyclerDatabaseFact]
    public void CancellingAGroupFurniReturnsItWithItsGroup()
    {
        using var fixture = new Fixture();
        fixture.Connection.Execute("UPDATE catalog_marketplace_offers SET group_id=5");

        Assert.Equal(5, Assert.IsType<InventoryItem>(fixture.Cancel()).GroupId);
        Assert.Equal(5, fixture.Connection.QuerySingle<int>("SELECT group_id FROM items_groups WHERE id=77"));
    }

    [RecyclerDatabaseFact]
    public void BuyingAGroupFurniDeliversItWithItsGroup()
    {
        using var fixture = new Fixture();
        fixture.Connection.Execute("UPDATE catalog_marketplace_offers SET group_id=5");

        Assert.Equal(5, fixture.Buy().Offer!.Delivery.GroupId);
        Assert.Equal(5, fixture.Connection.QuerySingle<int>("SELECT group_id FROM items_groups WHERE id=77"));
    }

    [RecyclerDatabaseFact]
    public void AGroupFurniWhoseGroupIsGoneComesBackWithoutAGroup()
    {
        foreach (var buy in new[] { false, true }) {
            using var fixture = new Fixture();
            fixture.Connection.Execute("UPDATE catalog_marketplace_offers SET group_id=6");

            var item = buy ? fixture.Buy().Offer!.Delivery : fixture.Cancel()!;

            Assert.Equal(0, item.GroupId);
            Assert.Equal(1, fixture.Connection.QuerySingle<int>("SELECT COUNT(*) FROM items WHERE id=77"));
            Assert.Equal(0, fixture.Connection.QuerySingle<int>("SELECT COUNT(*) FROM items_groups"));
        }
    }

    [RecyclerDatabaseFact]
    public async Task ACancelledGroupFurniReachesTheInventoryWithItsGroupLook()
    {
        using var fixture = new Fixture();
        fixture.Connection.Execute("UPDATE catalog_marketplace_offers SET group_id=5,limited_number=0,limited_stack=0,extra_data='0'");
        var definition = new ItemDefinition { Id = 10, ItemName = "gld_stool2", SpriteId = 42, Type = ItemType.Floor, InteractionType = InteractionType.GuildItem };
        var definitions = CatalogSnapshotTestSupport.Proxy<IItemDataManager>((method, _) => method == "get_Items"
            ? new Dictionary<uint, ItemDefinition> { [10] = definition } : throw new InvalidOperationException(method));
        var factory = CatalogSnapshotTestSupport.Proxy<IItemFactory>((method, _) => throw new InvalidOperationException(method));
        var manager = new MarketplaceManager(fixture.Source, definitions, factory, TimeProvider.System, groups: GroupLook(5));
        var owner = new Plus.HabboHotel.Users.Habbo { Id = 7, Inventory = new InventoryComponent { Furniture = new FurnitureInventoryComponent([], []) } };
        var (client, sent) = HabbiconTestSupport.Client(owner);
        owner.Client = client;

        Assert.True(await manager.TryCancelOffer(owner, 1));

        Assert.Equal(5, owner.Inventory.Furniture.GetItem(77)!.GroupId);
        var added = new Plus.Communication.Flash.FlashIncomingPacket { Buffer = Assert.Single(sent, packet => packet.Header == Plus.Communication.Packets.Outgoing.ServerPacketHeader.FurniListAddComposer).Payload };
        Assert.Equal(1, added.ReadInt());
        Assert.Equal(["0", "5", "b01010s21084", "84de00", "9844e7"], Assert.IsType<string[]>(GroupFurniInventoryTests.Entry.Read(added).Strings));
    }

    [RecyclerDatabaseFact]
    public async Task TakingBackEveryOfferReturnsAllUnsoldFurniOnceAndKeepsTheRest()
    {
        using var fixture = new Fixture();
        fixture.Connection.Execute("""
            INSERT INTO catalog_marketplace_offers(offer_id,state,user_id,furni_id,item_id,extra_data,limited_number,limited_stack,total_price,listed_at) VALUES
            (2,'1',7,78,10,'',0,0,100,'2040-01-01 00:00:00'),(3,'2',7,79,10,'',0,0,100,'2040-01-01 00:00:00'),
            (4,'1',8,80,10,'',0,0,100,'2040-01-01 00:00:00'),(5,'1',7,81,11,'',0,0,100,'2040-01-01 00:00:00')
            """);
        var (manager, owner, sent) = Returning(fixture, fixture.Source);

        Assert.Equal([1u, 2u], await manager.TryCancelAllOffers(owner));
        Assert.Equal([77u, 78u], fixture.Connection.Query<uint>("SELECT id FROM items WHERE user_id=7 AND room_id=0 ORDER BY id"));
        Assert.Equal([3u, 4u, 5u], fixture.Connection.Query<uint>("SELECT offer_id FROM catalog_marketplace_offers ORDER BY offer_id"));
        Assert.NotNull(owner.Inventory!.Furniture.GetItem(78));
        Assert.Single(sent, packet => packet.Header == Plus.Communication.Packets.Outgoing.ServerPacketHeader.FurniListUpdateComposer);
        Assert.Empty(await manager.TryCancelAllOffers(owner));
    }

    [RecyclerDatabaseFact]
    public async Task TakingBackEveryOfferIsAllOrNothing()
    {
        using var fixture = new Fixture();
        fixture.Connection.Execute("INSERT INTO catalog_marketplace_offers(offer_id,state,user_id,furni_id,item_id,extra_data,limited_number,limited_stack,total_price) VALUES(2,'1',7,78,10,'',0,0,100)");
        var (manager, owner, _) = Returning(fixture, new MarketplaceCommitFaultDatabase(fixture.Source, false));

        Assert.Empty(await manager.TryCancelAllOffers(owner));
        Assert.Equal((2, 0), fixture.Connection.QuerySingle<(int, int)>("SELECT (SELECT COUNT(*) FROM catalog_marketplace_offers),(SELECT COUNT(*) FROM items)"));
        Assert.Null(owner.Inventory!.Furniture.GetItem(77));
    }

    private static (MarketplaceManager Manager, Plus.HabboHotel.Users.Habbo Owner, List<(uint Header, byte[] Payload)> Sent) Returning(Fixture fixture, IDatabase database)
    {
        var definitions = CatalogSnapshotTestSupport.Proxy<IItemDataManager>((method, _) => method == "get_Items"
            ? new Dictionary<uint, ItemDefinition> { [10] = fixture.Definition } : throw new InvalidOperationException(method));
        var factory = CatalogSnapshotTestSupport.Proxy<IItemFactory>((method, _) => throw new InvalidOperationException(method));
        var owner = new Plus.HabboHotel.Users.Habbo { Id = 7, Inventory = new InventoryComponent { Furniture = new FurnitureInventoryComponent([], []) } };
        var (client, sent) = HabbiconTestSupport.Client(owner);
        owner.Client = client;

        return (new MarketplaceManager(database, definitions, factory, TimeProvider.System), owner, sent);
    }

    internal static Plus.HabboHotel.Groups.IGroupManager GroupLook(int groupId)
    {
        var group = new Plus.HabboHotel.Groups.Group(groupId, "group", "", "b01010s21084", 1, 7, null, 0, 19, 37, 0, false,
            new Plus.HabboHotel.Groups.GroupMembershipSnapshot([7], [], []));

        return CatalogSnapshotTestSupport.Proxy<Plus.HabboHotel.Groups.IGroupManager>((method, args) =>
        {
            switch (method) {
                case "TryGetGroup":
                    if ((int)args[0]! != groupId) {
                        return false;
                    }

                    args[1] = group;

                    return true;
                case "GetColourCode":
                    return (bool)args[1]! ? "84de00" : "9844e7";
                default:
                    throw new InvalidOperationException(method);
            }
        });
    }

    private sealed class Database(string connectionString) : IDatabase
    {
        public bool IsConnected() => true;
        public System.Data.IDbConnection Connection() => new MySqlConnection(connectionString);
    }

    private sealed class Fixture : IDisposable
    {
        private readonly MySqlConnection _admin;
        private readonly string _schema = "task_marketplace_cancel_" + Guid.NewGuid().ToString("N");
        public MySqlConnection Connection { get; }
        public MarketplaceCancellationStore Store { get; }
        private readonly IDatabase _database;
        public IDatabase Source => _database;
        public ItemDefinition Definition { get; } = new() { Id = 10, ItemName = "chair", SpriteId = 42, Type = ItemType.Floor, InteractionType = InteractionType.None };

        public Fixture()
        {
            SqlMapper.AddTypeHandler(new UtcDateTimeOffsetHandler());
            var options = new MySqlConnectionStringBuilder(Environment.GetEnvironmentVariable("RECYCLER_DATABASE")!) { Database = "information_schema", Pooling = false };
            _admin = new MySqlConnection(options.ConnectionString);
            _admin.Open();
            _admin.Execute($"CREATE DATABASE `{_schema}`");
            options.Database = _schema;
            _database = new Database(options.ConnectionString);
            Store = new MarketplaceCancellationStore(_database);
            Connection = new MySqlConnection(options.ConnectionString);
            Connection.Open();
            Connection.Execute("""
                CREATE TABLE catalog_marketplace_offers(offer_id INT UNSIGNED AUTO_INCREMENT PRIMARY KEY,state VARCHAR(1) DEFAULT '1',user_id INT,furni_id INT UNSIGNED,item_id INT UNSIGNED,extra_data TEXT,limited_number INT,limited_stack INT,total_price INT,asking_price INT DEFAULT 99,listed_at DATETIME(6),public_name VARCHAR(100) DEFAULT '',sprite_id INT UNSIGNED DEFAULT 42,item_type ENUM('1','2') DEFAULT '1') ENGINE=InnoDB;
                CREATE TABLE items(id INT UNSIGNED PRIMARY KEY,base_item INT UNSIGNED,user_id INT,room_id INT,x INT,y INT,z DOUBLE,wall_pos TEXT,rot INT,extra_data TEXT,limited_number INT,limited_stack INT) ENGINE=InnoDB;
                CREATE TABLE users(id INT PRIMARY KEY,credits INT); INSERT INTO users VALUES(7,0),(8,1000);
                CREATE TABLE catalog_marketplace_data(id INT AUTO_INCREMENT PRIMARY KEY,sprite INT,sold INT,avgprice INT);
                INSERT INTO catalog_marketplace_offers(offer_id,state,user_id,furni_id,item_id,extra_data,limited_number,limited_stack,total_price,asking_price,listed_at)
                VALUES(1,'1',7,77,10,'hello',3,10,100,99,'2040-01-01 00:00:00');
                """);
            Connection.Execute(File.ReadAllText(HabbiconPacketTests.Repo("Database/Migrations/136_MarketplaceSales.sql")));
            Connection.Execute("CREATE TABLE user_income_rewards(user_id INT,category TINYINT UNSIGNED,reward_type TINYINT UNSIGNED,amount INT,PRIMARY KEY(user_id,category,reward_type)) ENGINE=InnoDB");
            Connection.Execute("""
                CREATE TABLE `groups`(id INT UNSIGNED PRIMARY KEY) ENGINE=InnoDB; INSERT INTO `groups` VALUES(5);
                CREATE TABLE items_groups(id INT UNSIGNED PRIMARY KEY,group_id INT UNSIGNED NOT NULL DEFAULT 0,
                    FOREIGN KEY(group_id) REFERENCES `groups`(id) ON DELETE CASCADE,FOREIGN KEY(id) REFERENCES items(id) ON DELETE CASCADE) ENGINE=InnoDB;
                """);
            Connection.Execute(File.ReadAllText(HabbiconPacketTests.Repo("Database/Migrations/170_MarketplaceOfferGroup.sql")));
            Connection.Execute(File.ReadAllText(HabbiconPacketTests.Repo("Database/Migrations/170_MarketplaceOfferGroup.sql")));
        }

        public MarketplacePurchaseResult Buy(IDatabase? source = null, int liveCredits = 1000, int buyerId = 8, int offerId = 1) => new MarketplacePurchaseStore(source ?? _database).Claim(new MarketplacePurchaseRequest(
            offerId, buyerId, liveCredits, new DateTimeOffset(2039, 12, 31, 0, 0, 0, TimeSpan.Zero), _ => Definition,
            delivery => new InventoryItem
            {
                Id = delivery.FurniId,
                OwnerId = (uint)buyerId,
                Definition = Definition,
                ExtraData = FurniExtraData.Load(Definition, delivery.ExtraData, keepLegacy: true),
                UniqueNumber = delivery.LimitedNumber,
                UniqueSeries = delivery.LimitedStack,
                GroupId = delivery.GroupId
            }));

        public InventoryItem? Cancel(int owner = 7, IDatabase? source = null) => (source == null ? Store : new MarketplaceCancellationStore(source)).Cancel(owner, 1, _ => Definition, delivery => new Item
        {
            Id = delivery.FurniId,
            OwnerId = (uint)owner,
            Definition = delivery.Definition,
            ExtraData = FurniExtraData.Load(delivery.Definition, delivery.ExtraData, keepLegacy: true),
            UniqueNumber = delivery.LimitedNumber,
            UniqueSeries = delivery.LimitedStack,
            GroupId = delivery.GroupId
        }.ToInventoryItem()!);

        public void Dispose()
        {
            Connection.Dispose();
            _admin.Execute($"DROP DATABASE IF EXISTS `{_schema}`");
            _admin.Dispose();
        }
    }
}
