using System.Data;
using Dapper;
using MySqlConnector;
using Plus.Communication.Packets.Outgoing;
using Plus.Database;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.Trading;
using Plus.HabboHotel.Users.Inventory.Furniture;
using Xunit;

namespace Plus.Tests;

[Collection("Trade game fixture")]
public sealed class TradePublicationDatabaseTests
{
    [FoundationRuntimeDatabaseFact]
    public Task FurnitureTradesPublishOnlyAfterTheCommitIsConfirmed() => FoundationRuntimeDatabase.Run((database, connection) =>
    {
        connection.Execute("""
            INSERT INTO users (id, username, credits) VALUES (7, 'sender', 10), (8, 'recipient', 20);
            INSERT INTO items (id, user_id, base_item, extra_data) SELECT 60, 7, MIN(id), '' FROM furniture;
            """);
        using var fixture = new TradeConfirmationServiceTests.TradeFixture();
        var sender = fixture.Join(7, 1);
        var recipient = fixture.Join(8, 2);
        sender.Habbo.Credits = 10;
        recipient.Habbo.Credits = 20;
        var chair = new InventoryItem
        {
            Id = 60,
            OwnerId = 7,
            Definition = new ItemDefinition { Id = 900, Type = ItemType.Floor, SpriteId = 11, AllowTrade = true }
        };
        Assert.NotNull(sender.Habbo.Inventory);
        Assert.NotNull(recipient.Habbo.Inventory);
        var from = sender.Habbo.Inventory.Furniture;
        var to = recipient.Habbo.Inventory.Furniture;
        Assert.True(from.AddItem(chair));

        Trade Attempt(bool commit, bool recoveryAvailable = true)
        {
            sender.Packets.Clear();
            recipient.Packets.Clear();
            var fault = new MarketplaceCommitFaultDatabase(database, commit, recoveryAvailable);
            var store = new RoomTradingComponent(fault, TimeProvider.System, TestRoomSettings.Empty);
            var trade = new Trade(1, sender.RoomUser, recipient.RoomUser, fixture.Room, store, TestRoomSettings.Empty);
            var owner = trade.Users.Single(user => user.RoomUser.UserId == chair.OwnerId);
            owner.OfferedItems.Add(chair.Id, chair);

            return trade;
        }

        (int Owner, int Logs, int Receipts) State() => connection.QuerySingle<(int, int, int)>("""
            SELECT user_id, (SELECT COUNT(*) FROM logs_client_trade),
                (SELECT COUNT(*) FROM marketplace_operations WHERE user_id = 7 AND kind = 'trade')
            FROM items WHERE id = 60
            """);

        Assert.False(Attempt(commit: false).ProcessItems());
        Assert.Equal((7, 0, 0), State());
        Assert.Same(chair, from.GetItem(chair.Id));
        Assert.False(to.HasItem(chair.Id));
        Assert.Equal([ServerPacketHeader.BroadcastMessageAlertComposer], sender.Sent);
        Assert.Equal([ServerPacketHeader.BroadcastMessageAlertComposer], recipient.Sent);

        Assert.True(Attempt(commit: true).ProcessItems());
        Assert.Equal((8, 1, 1), State());
        Assert.False(from.HasItem(chair.Id));
        Assert.Same(chair, to.GetItem(chair.Id));
        Assert.Equal(8u, chair.OwnerId);
        Assert.Equal([ServerPacketHeader.FurniListRemoveComposer], sender.Sent);
        Assert.Equal([ServerPacketHeader.FurniListAddComposer, ServerPacketHeader.FurniListNotificationComposer], recipient.Sent);

        // On the return trade neither participant may keep playing with uncertain ownership.
        Assert.False(Attempt(commit: true, recoveryAvailable: false).ProcessItems());
        Assert.Equal((7, 2, 2), State());
        Assert.True(sender.Session.Closed.IsCancellationRequested);
        Assert.True(recipient.Session.Closed.IsCancellationRequested);
        Assert.True(sender.Habbo.CurrencyPersistenceUncertain);
        Assert.True(recipient.Habbo.CurrencyPersistenceUncertain);
        Assert.Empty(sender.Sent);
        Assert.Empty(recipient.Sent);

        return Task.CompletedTask;
    });

    [FoundationRuntimeDatabaseFact]
    public Task FailedTradeReceiptNeverPublishesTheRedemption() => FoundationRuntimeDatabase.Run((database, connection) =>
    {
        connection.Execute("""
            INSERT INTO users (id, username, credits) VALUES (7, 'sender', 0), (8, 'recipient', 20);
            INSERT INTO items (id, user_id, base_item, extra_data) SELECT 60, 7, MIN(id), '' FROM furniture;
            CREATE TRIGGER refuse BEFORE INSERT ON marketplace_operations FOR EACH ROW SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'refused'
            """);
        using var fixture = new TradeConfirmationServiceTests.TradeFixture();
        var sender = fixture.Join(7, 1);
        var recipient = fixture.Join(8, 2);
        recipient.Habbo.Credits = 20;
        var coin = new InventoryItem
        {
            Id = 60,
            OwnerId = 7,
            Definition = new ItemDefinition { Type = ItemType.Floor, InteractionType = InteractionType.Exchange, BehaviourData = 10 }
        };
        var inventory = sender.Habbo.Inventory!.Furniture;
        Assert.True(inventory.AddItem(coin));
        var settings = new TestRoomSettings(new() { ["trading.auto_exchange_redeemables"] = "1" });
        var beforeReturn = new List<(bool OwnsCoin, int Credits)>();
        var observed = CatalogSnapshotTestSupport.Proxy<IDatabase>((_, _) =>
        {
            var sql = (MySqlConnection)database.Connection();
            sql.StateChange += (_, state) =>
            {
                if (state.CurrentState == ConnectionState.Closed) {
                    beforeReturn.Add((inventory.HasItem(coin.Id), recipient.Habbo.Credits));
                }
            };

            return sql;
        });
        var store = new RoomTradingComponent(observed, TimeProvider.System, settings);
        var trade = new Trade(1, sender.RoomUser, recipient.RoomUser, fixture.Room, store, settings);
        trade.Users[0].OfferedItems.Add(coin.Id, coin);

        Assert.False(trade.ProcessItems());
        Assert.Equal(7, connection.QuerySingle<int>("SELECT user_id FROM items WHERE id = 60"));
        Assert.Equal(20, connection.QuerySingle<int>("SELECT credits FROM users WHERE id = 8"));
        Assert.Equal(0, connection.QuerySingle<int>("SELECT COUNT(*) FROM logs_client_trade"));
        Assert.Equal((true, 20), Assert.Single(beforeReturn));
        Assert.Equal([ServerPacketHeader.BroadcastMessageAlertComposer], sender.Sent);
        Assert.Equal([ServerPacketHeader.BroadcastMessageAlertComposer], recipient.Sent);

        connection.Execute("DROP TRIGGER refuse");
        sender.Packets.Clear();
        recipient.Packets.Clear();
        Assert.True(trade.ProcessItems());
        Assert.Equal(0, connection.QuerySingle<int>("SELECT COUNT(*) FROM items WHERE id = 60"));
        Assert.Equal(30, connection.QuerySingle<int>("SELECT credits FROM users WHERE id = 8"));
        Assert.False(inventory.HasItem(coin.Id));
        Assert.Equal(30, recipient.Habbo.Credits);
        Assert.Equal([ServerPacketHeader.FurniListRemoveComposer], sender.Sent);
        Assert.Equal([ServerPacketHeader.CreditBalanceComposer], recipient.Sent);

        return Task.CompletedTask;
    });
}
