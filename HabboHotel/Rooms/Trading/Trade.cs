using Plus.HabboHotel.Catalog.Marketplace;
using Plus.Communication.Packets;
using Plus.Communication.Packets.Outgoing.Inventory.Furni;
using Plus.Communication.Packets.Outgoing.Inventory.Purse;
using Plus.Communication.Packets.Outgoing.Inventory.Trading;
using Plus.Communication.Packets.Outgoing.Moderation;
using Plus.HabboHotel.Items;
using Plus.Core;
using Plus.Core.Settings;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.Inventory.Furniture;

namespace Plus.HabboHotel.Rooms.Trading;

public sealed class Trade
{
    private readonly Room _instance;

    internal Trade(int id, RoomUser playerOne, RoomUser playerTwo, Room room, ITradeStore store, ISettingsManager settings)
    {
        Id = id;
        CanChange = true;
        _instance = room;
        _store = store;
        _settings = settings;
        Users = new TradeUser[2];
        Users[0] = new(playerOne);
        Users[1] = new(playerTwo);
        playerOne.IsTrading = true;
        playerOne.TradeId = Id;
        playerOne.TradePartner = playerTwo.UserId;
        playerTwo.IsTrading = true;
        playerTwo.TradeId = Id;
        playerTwo.TradePartner = playerOne.UserId;
    }
    private readonly ITradeStore _store;
    private readonly ISettingsManager _settings;

    public int Id { get; set; }
    internal Lock Sync { get; } = new();
    public TradeUser[] Users { get; set; }
    public bool CanChange { get; set; }

    public bool AllAccepted
    {
        get
        {
            foreach (var user in Users) {
                if (user == null) {
                    continue;
                }

                if (!user.HasAccepted) {
                    return false;
                }
            }

            return true;
        }
    }

    public void SendPacket(IServerPacket packet)
    {
        foreach (var user in Users) {
            if (user?.RoomUser?.GetClient() is not { } client) {
                continue;
            }

            client.Send(packet);
        }
    }

    public void RemoveAccepted()
    {
        foreach (var user in Users) {
            if (user == null) {
                continue;
            }

            user.HasAccepted = false;
        }
    }

    public void EndTrade(int userId)
    {
        foreach (var tradeUser in Users) {
            if (tradeUser == null || tradeUser.RoomUser == null) {
                continue;
            }

            RemoveTrade(tradeUser.RoomUser.UserId);
        }

        SendPacket(new TradingClosedComposer(userId));
        _instance.GetTrading().RemoveTrade(Id);
    }

    public void Finish()
    {
        var firstHabbo = Users[0].RoomUser.GetClient()?.GetHabbo();
        var secondHabbo = Users[1].RoomUser.GetClient()?.GetHabbo();

        if (firstHabbo == null || secondHabbo == null) {
            EndTrade(0);

            return;
        }

        var firstInventory = firstHabbo.Id < secondHabbo.Id ? firstHabbo.InventoryMutationSync : secondHabbo.InventoryMutationSync;
        var secondInventory = firstHabbo.Id < secondHabbo.Id ? secondHabbo.InventoryMutationSync : firstHabbo.InventoryMutationSync;

        lock (firstInventory)
            lock (secondInventory) {
                if (!ProcessItems()) {
                    EndTrade(0);

                    return;
                }

                foreach (var tradeUser in Users) {
                    RemoveTrade(tradeUser.RoomUser.UserId);
                }

                _instance.GetTrading().RemoveTrade(Id);

                foreach (var tradeUser in Users) {
                    var client = tradeUser.RoomUser.GetClient();

                    if (client != null) {
                        PublishCommitted(() => client.Send(new TradingFinishComposer()));
                    }
                }
            }

        _instance.Plugins?.TradeCompleted(firstHabbo, secondHabbo, _instance);
    }

    public void RemoveTrade(int userId)
    {
        var tradeUser = Users[0];

        if (tradeUser.RoomUser.UserId != userId) {
            tradeUser = Users[1];
        }

        tradeUser.RoomUser.RemoveStatus("trd");
        tradeUser.RoomUser.UpdateNeeded = true;
        tradeUser.RoomUser.IsTrading = false;
        tradeUser.RoomUser.TradeId = 0;
        tradeUser.RoomUser.TradePartner = 0;
    }

    public bool ProcessItems()
    {
        var userOne = Users[0].OfferedItems.Values.ToList();
        var userTwo = Users[1].OfferedItems.Values.ToList();
        var clientOne = Users[0].RoomUser?.GetClient();
        var clientTwo = Users[1].RoomUser?.GetClient();

        if (clientOne?.GetHabbo() is not { } habboOne || clientTwo?.GetHabbo() is not { } habboTwo) {
            return false;
        }

        var autoRedeem = _settings.TryGetValue("trading.auto_exchange_redeemables") == "1";
        var firstWallet = habboOne.Id < habboTwo.Id ? habboOne.WalletSync : habboTwo.WalletSync;
        var secondWallet = habboOne.Id < habboTwo.Id ? habboTwo.WalletSync : habboOne.WalletSync;

        lock (firstWallet)
            lock (secondWallet) {
                var firstInventory = habboOne.Inventory?.Furniture;
                var secondInventory = habboTwo.Inventory?.Furniture;

                if (firstInventory == null || secondInventory == null) {
                    return false;
                }

                if (habboOne.WalletClosed || habboTwo.WalletClosed ||
                    !CanTransfer(firstInventory, secondInventory, userOne) || !CanTransfer(secondInventory, firstInventory, userTwo)) {
                    return FailTrade();
                }

                var transfers = userOne.Select(item => Transfer(habboOne, habboTwo, item, autoRedeem))
                    .Concat(userTwo.Select(item => Transfer(habboTwo, habboOne, item, autoRedeem))).ToArray();
                int firstBalance;
                int secondBalance;

                try {
                    firstBalance = checked(habboOne.Credits + RedeemedCredits(userTwo, autoRedeem));
                    secondBalance = checked(habboTwo.Credits + RedeemedCredits(userOne, autoRedeem));

                    if (!_store.Commit(transfers, habboOne.Id, habboTwo.Id, firstBalance, secondBalance,
                        string.Concat(userOne.Select(item => $"{item.Id};")), string.Concat(userTwo.Select(item => $"{item.Id};")))) {
                        return FailTrade();
                    }
                }
                catch (MarketplaceOutcomeUnknownException) {
                    habboOne.CurrencyPersistenceUncertain = true;
                    habboTwo.CurrencyPersistenceUncertain = true;
                    clientOne.Disconnect();
                    clientTwo.Disconnect();

                    return false;
                }
                catch {
                    return FailTrade();
                }

                habboOne.Credits = firstBalance;
                habboTwo.Credits = secondBalance;
                ApplyItems(firstInventory, secondInventory, habboTwo.Id, userOne, autoRedeem);
                ApplyItems(secondInventory, firstInventory, habboOne.Id, userTwo, autoRedeem);
                PublishTransfers(clientOne, clientTwo, userOne, autoRedeem);
                PublishTransfers(clientTwo, clientOne, userTwo, autoRedeem);
            }

        return true;
    }

    private bool FailTrade()
    {
        SendPacket(new BroadcastMessageAlertComposer("Error! Trading Failed!"));

        return false;
    }

    private static bool CanTransfer(FurnitureInventoryComponent sender, FurnitureInventoryComponent recipient, IEnumerable<InventoryItem> items) =>
        items.All(item => !item.IsBuildersClub && item.Rental == null && (item.IsFloorItem || item.IsWallItem) &&
            ReferenceEquals(sender.GetItem(item.Id), item) && !recipient.HasItem(item.Id));

    private static bool ShouldRedeem(InventoryItem item, bool autoRedeem) =>
        autoRedeem && item.Definition.RedeemableForCredits && item.Definition.BehaviourData > 0;

    private static int RedeemedCredits(IEnumerable<InventoryItem> items, bool autoRedeem) =>
        items.Where(item => ShouldRedeem(item, autoRedeem)).Sum(item => item.Definition.BehaviourData);

    private static TradeTransfer Transfer(Habbo sender, Habbo recipient, InventoryItem item, bool autoRedeem) =>
        new(item.Id, sender.Id, recipient.Id, ShouldRedeem(item, autoRedeem));

    private static void ApplyItems(FurnitureInventoryComponent sender, FurnitureInventoryComponent recipient, int recipientId,
        IEnumerable<InventoryItem> items, bool autoRedeem)
    {
        foreach (var item in items) {
            sender.RemoveItem(item.Id);

            if (!ShouldRedeem(item, autoRedeem)) {
                item.OwnerId = (uint)recipientId;
                recipient.AddItem(item);
            }
        }
    }

    internal InventoryItemSnapshot CaptureGroupItem(InventoryItem item) => InventoryItemSnapshot.Capture(item, _instance.FindGuildAppearance(item.GroupId));

    private void PublishTransfers(GameClient sender, GameClient recipient, IEnumerable<InventoryItem> items, bool autoRedeem)
    {
        var creditsChanged = false;

        foreach (var item in items) {
            PublishCommitted(() => sender.Send(new FurniListRemoveComposer(item.Id)));

            if (ShouldRedeem(item, autoRedeem)) {
                creditsChanged = true;
                continue;
            }

            PublishCommitted(() => recipient.Send(new FurniListAddComposer(GuildFurnitureAppearance.IsGuildFurni(item.Definition)
                ? CaptureGroupItem(item) : InventoryItemSnapshot.Capture(item))));
            PublishCommitted(() => recipient.Send(new FurniListNotificationComposer(item.Id, 1)));
        }

        if (creditsChanged) {
            PublishCommitted(() => recipient.Send(new CreditBalanceComposer(recipient.GetHabbo().Credits)));
        }
    }

    internal static void PublishCommitted(Action publish)
    {
        try {
            publish();
        }
        catch (Exception exception) {
            ExceptionLogger.LogException(exception);
        }
    }

    internal static void ReceiveTradedItem(GameClient recipient, InventoryItem item, bool autoRedeem, ITradeStore store)
    {
        var habbo = recipient.GetHabbo();

        if (ShouldRedeem(item, autoRedeem)) {
            lock (habbo.WalletSync) {
                if (!habbo.WalletClosed) {
                    var balance = checked(habbo.Credits + item.Definition.BehaviourData);
                    MarketplaceCommit.Guard(habbo, () =>
                    {
                        store.RedeemItem(item.Id, item.OwnerId, habbo.Id, balance);

                        return true;
                    });
                    habbo.Credits = balance;
                    recipient.Send(new CreditBalanceComposer(habbo.Credits));

                    return;
                }
            }
        }

        // ProcessItems only trades between loaded inventories, so the received item always has somewhere to go.
        var inventory = habbo.Inventory ?? throw new InvalidOperationException("The trade recipient has no loaded inventory.");

        // A wallet saved for shutdown cannot receive credits; transfer the voucher intact.
        store.TransferItem(item.Id, item.OwnerId, habbo.Id);
        item.OwnerId = (uint)habbo.Id;

        if (inventory.Furniture.AddItem(item)) {
            recipient.Send(new FurniListAddComposer(InventoryItemSnapshot.Capture(item)));
            recipient.Send(new FurniListNotificationComposer(item.Id, 1));
        }
    }
}
