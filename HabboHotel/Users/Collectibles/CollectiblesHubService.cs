using Plus.Communication.Packets.Outgoing.Collectibles;
using Plus.Communication.Packets.Outgoing.Inventory.Furni;
using Plus.Core.Settings;
using Plus.Database;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Users.Inventory.Furniture;

namespace Plus.HabboHotel.Users.Collectibles;

/// <summary>The Collectibles hub uses Emeralds for purchases and minting.</summary>
public interface ICollectiblesHubService
{
    Task SendWallets(GameClient session);
    Task SendCollectorScore(GameClient session, string wallet);
    Task SendCollections(GameClient session, string wallet);
    Task ClaimCollectionBonus(GameClient session, string collectionId, string wallet);
    Task ClaimCollectionReward(GameClient session, string collectionId, string wallet);
    Task SendStoreOffers(GameClient session);
    Task PurchaseStoreOffer(GameClient session, string productCode, string wallet);
    Task SendMintableItemTypes(GameClient session);
    Task SendMintingEnabled(GameClient session);
    Task Mint(GameClient session, int itemId, string wallet);
    Task SendRewardClaims(GameClient session, string wallet);
    Task ClaimRewards(GameClient session);
}

public sealed class CollectiblesHubService(IDatabase database, ISettingsManager settings, TimeProvider clock) : ICollectiblesHubService
{
    private const string MintingEnabledSetting = "collectibles.minting.enabled";

    public Task SendWallets(GameClient session) => Run(session, habbo =>
    {
        using (var store = new CollectiblesHubStore(database, clock)) {
            session.Send(new CollectibleWalletAddressesComposer(store.WalletAddress(habbo.Id)));
        }

        session.Send(new EmeraldBalanceComposer(habbo.Currencies[ActivityPointType.Emerald]));
    });

    public Task SendCollectorScore(GameClient session, string wallet) => Run(session, habbo =>
    {
        using var store = new CollectiblesHubStore(database, clock);

        if (store.CollectorScore(habbo.Id, wallet) is { } score) {
            session.Send(new CollectorScoreComposer(score.Score, score.Highest, score.Level));
        }
    });

    public Task SendCollections(GameClient session, string wallet) => Run(session, habbo =>
    {
        using var store = new CollectiblesHubStore(database, clock);

        if (store.Collections(habbo.Id, wallet) is { } book) {
            session.Send(new NftCollectionsComposer(book, clock.GetUtcNow()));
        }
    });

    public Task ClaimCollectionBonus(GameClient session, string collectionId, string wallet) =>
        ClaimSetPrize(session, collectionId, wallet, SetPrize.Bonus);

    public Task ClaimCollectionReward(GameClient session, string collectionId, string wallet) =>
        ClaimSetPrize(session, collectionId, wallet, SetPrize.Reward);

    public Task SendStoreOffers(GameClient session) => Run(session, _ =>
    {
        using var store = new CollectiblesHubStore(database, clock);
        session.Send(new NftStoreOffersComposer(store.StoreOffers()));
    });

    public Task PurchaseStoreOffer(GameClient session, string productCode, string wallet) => Run(session, habbo =>
    {
        int? emeralds;

        lock (habbo.WalletSync) {
            emeralds = habbo.WalletClosed ? null : TryBuyStoreOffer(habbo, productCode, wallet);
        }

        session.Send(new NftStorePurchaseResultComposer((short)(emeralds is null ? 1 : 0)));

        if (emeralds is { } balance) {
            session.Send(new EmeraldBalanceComposer(balance));
        }
    });

    public Task SendMintableItemTypes(GameClient session) => Run(session, _ =>
    {
        using var store = new CollectiblesHubStore(database, clock);
        session.Send(new CollectibleMintableItemTypesComposer(store.MintableItems()));
    });

    public Task SendMintingEnabled(GameClient session) => Run(session, _ => session.Send(new CollectibleMintingEnabledComposer(MintingEnabled)));

    public Task Mint(GameClient session, int itemId, string wallet) => Run(session, habbo =>
    {
        lock (habbo.WalletSync) {
            if (habbo.WalletClosed || !MintingEnabled || habbo.Inventory is not { } inventory
                || inventory.Furniture.GetItem((uint)itemId) is not { } item || item.OwnerId != (uint)habbo.Id || item.Rental != null || !item.TryReserve()) {
                session.Send(new MintCollectibleResultComposer(0));

                return;
            }

            try {
                if (!ReferenceEquals(inventory.Furniture.GetItem(item.Id), item) || TryMint(habbo, item, wallet) is not { } emeralds) {
                    session.Send(new MintCollectibleResultComposer(0));

                    return;
                }

                inventory.Furniture.RemoveItem(item.Id);
                session.Send(new FurniListRemoveComposer(item.Id));
                session.Send(new EmeraldBalanceComposer(emeralds));
                session.Send(new MintCollectibleResultComposer(1));
            }
            finally {
                item.ReleaseReservation();
            }
        }
    });

    public Task SendRewardClaims(GameClient session, string wallet) => Run(session, habbo =>
    {
        using var store = new CollectiblesHubStore(database, clock);
        var (address, claims) = store.RewardClaims(habbo.Id, wallet);
        session.Send(new NftClaimsComposer(address, claims));
    });

    public Task ClaimRewards(GameClient session) => Run(session, habbo =>
    {
        int given;

        using (var store = new CollectiblesHubStore(database, clock)) {
            given = store.ClaimRewards(habbo.Id);
        }

        session.Send(new NftClaimResultComposer((short)(given > 0 ? 0 : 1)));
    });

    private bool MintingEnabled => settings.TryGetValue(MintingEnabledSetting) == "1";

    private static Task Run(GameClient session, Action<Habbo> action)
    {
        if (session.GetHabbo() is { } habbo) {
            action(habbo);
        }

        return Task.CompletedTask;
    }

    private Task ClaimSetPrize(GameClient session, string collectionId, string wallet, SetPrize prize) => Run(session, habbo =>
    {
        bool claimed;

        using (var store = new CollectiblesHubStore(database, clock)) {
            claimed = store.TryClaimSetPrize(habbo.Id, collectionId, wallet, prize);
        }

        session.Send(prize == SetPrize.Bonus
            ? new NftCollectionBonusClaimResultComposer(collectionId, wallet, claimed)
            : new NftCollectionRewardClaimResultComposer(collectionId, wallet, claimed));
    });

    private int? TryBuyStoreOffer(Habbo habbo, string productCode, string wallet)
    {
        using var store = new CollectiblesHubStore(database, clock);
        using var purchase = store.BeginPurchase();

        if (purchase.LockWallet(habbo.Id, wallet) is not { } address || purchase.LockOffer(productCode, address) is not { } offer
            || Spend(purchase, habbo, offer.EmeraldPrice) is not { } emeralds) {
            return null;
        }

        purchase.Commit(address, offer.ProductCode, "shop");
        habbo.Currencies[ActivityPointType.Emerald] = emeralds;

        return emeralds;
    }

    private int? TryMint(Habbo habbo, InventoryItem item, string wallet)
    {
        using var store = new CollectiblesHubStore(database, clock);
        using var purchase = store.BeginPurchase();

        if (purchase.LockWallet(habbo.Id, wallet) is not { } address) {
            return null;
        }

        var mintable = purchase.FindMintable(clock.GetUtcNow().UtcDateTime, item.Definition.Type == ItemType.Wall ? "i" : "s", item.Definition.SpriteId);

        if (mintable is null || Spend(purchase, habbo, mintable.EmeraldPrice) is not { } emeralds || !purchase.ConsumeItem(item.Id, habbo.Id)) {
            return null;
        }

        purchase.Commit(address, mintable.ProductCode, "mint");
        habbo.Currencies[ActivityPointType.Emerald] = emeralds;

        return emeralds;
    }

    // The live wallet is authoritative until logout. Publish the new balance only after commit.
    private static int? Spend(CollectiblesHubStore.Purchase purchase, Habbo habbo, int price)
    {
        var balance = habbo.Currencies[ActivityPointType.Emerald] - price;

        if (price < 0 || balance < 0) {
            return null;
        }

        purchase.SaveEmeralds(habbo.Id, balance);

        return balance;
    }
}
