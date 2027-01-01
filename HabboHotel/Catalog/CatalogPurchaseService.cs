using Plus.HabboHotel.Users.Inventory.Bots;
using Microsoft.Extensions.Logging;
using Plus.Communication.Packets;
using Plus.HabboHotel.Rooms.AI;
using System.Data;
using System.Globalization;
using Plus.Communication.Packets.Outgoing.Catalog;
using Plus.Communication.Packets.Outgoing.Inventory.AvatarEffect;
using Plus.Communication.Packets.Outgoing.Inventory.Bots;
using Plus.Communication.Packets.Outgoing.Inventory.Furni;
using Plus.Communication.Packets.Outgoing.Inventory.Pets;
using Plus.Communication.Packets.Outgoing.Inventory.Purse;
using Plus.Communication.Packets.Outgoing.Notifications;
using Plus.Core;
using Plus.Core.Settings;
using Plus.HabboHotel.Achievements;
using Plus.HabboHotel.Badges;
using Plus.HabboHotel.Catalog.BuildersClub;
using Plus.HabboHotel.Catalog.LimitedSales;
using Plus.HabboHotel.Catalog.TargetedOffers;
using Plus.HabboHotel.Catalog.Utilities;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Groups;
using Plus.HabboHotel.Groups.Forums;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.Rentals;
using Plus.HabboHotel.Quests;
using Plus.HabboHotel.Rooms.Chat.Filter;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.Effects;
using Plus.HabboHotel.Habbicons;
using Plus.Communication.Packets.Outgoing.Habbicons;
using Plus.Communication.Packets.Outgoing.Users;
using Plus.HabboHotel.Subscriptions;
using Plus.Plugins;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Catalog;

public sealed record CatalogPurchaseRequest(int PageId, int OfferId, string ExtraData, int Amount);

/// <summary>Credits and activity points of one points type.</summary>
public sealed record CatalogPrice(int Credits, int Points, int PointsType)
{
    /// <summary>The price of count items, or null when it does not fit.</summary>
    public CatalogPrice? Times(int count)
    {
        var credits = (long)Credits * count;
        var points = (long)Points * count;

        return credits is >= int.MinValue and <= int.MaxValue && points is >= int.MinValue and <= int.MaxValue
            ? new((int)credits, (int)points, PointsType)
            : null;
    }
}

[Singleton]
public interface ICatalogPurchaseService
{
    void Purchase(GameClient session, CatalogPurchaseRequest request);

    /// <summary>Sells the offer amount times for the total price. The claim runs in the charge transaction before delivery,
    /// and a failed claim takes nothing. True only when the products were delivered.</summary>
    bool PurchaseTargeted(GameClient session, CatalogPage page, CatalogOffer offer, int amount, CatalogPrice total,
        Func<IDbConnection, IDbTransaction, bool> claim);
}

public sealed class CatalogPurchaseService : ICatalogPurchaseService
{
    private readonly ICatalogManager _catalogManager;
    private readonly IPlannedShutdown? _plannedShutdown;
    private readonly IHabbiconService _habbicons;
    private readonly IHabbiconAchievementService? _habbiconAchievements;
    private readonly ISettingsManager _settingsManager;
    private readonly IAchievementManager _achievementManager;
    private readonly IItemDataManager _itemManager;
    private readonly IBadgeManager _badgeManager;
    private readonly IItemFactory _itemFactory;
    private readonly ICatalogBotPurchaseStore _botPurchases;
    private readonly IClubMembershipService _clubMemberships;
    private readonly IClubRewards _clubRewards;
    private readonly IRewardTrackManager _rewardTracks;
    private readonly IAvatarEffectStore _avatarEffects;
    private readonly IGroupManager _groups;
    private readonly IGroupForumStore _forums;
    private readonly ICatalogFurniExtraData _furniExtraData;
    private readonly IWordFilterManager _wordFilter;
    private readonly TimeProvider _clock;
    private readonly ILogger<CatalogPurchaseService> _logger;
    private readonly IBuildersClubService? _buildersClub;
    private readonly IGamePlugins? _plugins;
    private readonly IFurniRentalStore? _rentals;
    private readonly ILimitedSaleService? _limitedSales;
    // Window id the client's club purchase page requests offers for.
    private const int ClubWindow = 1;
    public const int MostPerPurchase = 100;

    public CatalogPurchaseService(ICatalogManager catalogManager,
        ISettingsManager settingsManager,
        IAchievementManager achievementManager,
        IItemDataManager itemManager,
        IBadgeManager badgeManager,
        IItemFactory itemFactory,
        ICatalogBotPurchaseStore botPurchases,
        IHabbiconService habbicons,
        IClubMembershipService clubMemberships, IClubRewards clubRewards, IRewardTrackManager rewardTracks, IAvatarEffectStore avatarEffects,
        IGroupManager groups, IGroupForumStore forums, ICatalogFurniExtraData furniExtraData, IWordFilterManager wordFilter,
        TimeProvider clock, ILogger<CatalogPurchaseService> logger, IBuildersClubService? buildersClub = null,
        IPlannedShutdown? plannedShutdown = null, IHabbiconAchievementService? habbiconAchievements = null, IGamePlugins? plugins = null,
        IFurniRentalStore? rentals = null, ILimitedSaleService? limitedSales = null)
    {
        _rentals = rentals;
        _limitedSales = limitedSales;
        _plugins = plugins;
        _plannedShutdown = plannedShutdown;
        _buildersClub = buildersClub;
        _catalogManager = catalogManager;
        _habbicons = habbicons;
        _habbiconAchievements = habbiconAchievements;
        _settingsManager = settingsManager;
        _achievementManager = achievementManager;
        _itemManager = itemManager;
        _badgeManager = badgeManager;
        _itemFactory = itemFactory;
        _botPurchases = botPurchases;
        _clubMemberships = clubMemberships;
        _clubRewards = clubRewards;
        _rewardTracks = rewardTracks;
        _avatarEffects = avatarEffects;
        _groups = groups;
        _forums = forums;
        _furniExtraData = furniExtraData;
        _wordFilter = wordFilter;
        _clock = clock;
        _logger = logger;
    }
    public void Purchase(GameClient session, CatalogPurchaseRequest request)
    {
        if (!CatalogOpen(session)) {
            return;
        }

        var utcNow = _clock.GetUtcNow();
        var pageId = request.PageId;
        var offerId = request.OfferId;
        var extraData = request.ExtraData;
        var amount = request.Amount;

        if (!_catalogManager.TryGetPage(pageId, out var page)) {
            return;
        }

        // Builders Club pages are placed from, never bought from.
        if (!page.CanOpen(session.GetHabbo()) || page.IsBuildersClub) {
            return;
        }

        if (page.Layout is "club_buy" or "vip_buy" or "loyalty_vip_buy") {
            if (amount != 1 || _plannedShutdown?.IsPending == true) {
                session.Send(new PurchaseErrorComposer(PurchaseError.Unavailable));

                return;
            }

            PurchaseClubOffer(session, pageId, offerId, utcNow);

            return;
        }

        if (!page.Offers.TryGetValue(offerId, out var offer) || !offer.Enabled) {
            return;
        }

        if (!offer.CanPurchase(session.GetHabbo())) {
            session.Send(new PurchaseNotAllowedComposer(PurchaseNotAllowedReason.HabboClubRequired));

            return;
        }

        if (ClosedForShutdown(session, offer)) {
            return;
        }

        var product = offer.Product;

        if (product.Type == CatalogProductType.Habbicon) {
            try {
                if (amount != 1 || offer.IsLimited) {
                    throw new HabbiconRejected(HabbiconActionError.InvalidRequest);
                }

                if (WouldSellHabbicon(session.GetHabbo(), offer, product.HabbiconId) && !MayBuy(session, pageId, offerId, offer.LocalizationKey, 1)) {
                    return;
                }

                var change = _habbicons.BuyCatalog(session.GetHabbo(), product.HabbiconId, offer.CostCredits, offer.CostPoints, offer.PointsType);
                HabbiconMessages.Publish(session, change);
                session.Send(new PurchaseOKComposer());
                _plugins?.PurchaseCompleted(session.GetHabbo(), new(pageId, offerId, offer.LocalizationKey, 1, offer.CostCredits, offer.CostPoints, offer.PointsType));
                _habbiconAchievements?.Reconcile(session, change.Snapshot);
            }
            catch (HabbiconRejected rejected) {
                session.Send(new PurchaseErrorComposer((PurchaseError)rejected.Code));
            }
            catch (MySqlConnector.MySqlException exception) {
                _logger.LogError(exception, "Failed to purchase habbicon {HabbiconId}", product.HabbiconId);
                session.Send(new PurchaseErrorComposer(PurchaseError.DeliveryFailed));
            }

            return;
        }

        if (offer.Release != null) {
            switch (_limitedSales?.PhaseOf(offer) ?? LimitedPhase.Waiting) {
                case LimitedPhase.Waiting:
                    session.Send(new PurchaseNotAllowedComposer(PurchaseNotAllowedReason.Unknown));

                    return;
                case LimitedPhase.Raffle:
                    EnterRaffle(session, _limitedSales!, pageId, offer, extraData, utcNow);

                    return;
                case LimitedPhase.Drawing:
                    session.Send(new PurchaseErrorComposer(PurchaseError.LimitedQueueIsBusy));

                    return;
            }
        }

        if (amount is < 1 or > MostPerPurchase || !ItemUtility.CanSelectAmount(offer)) {
            amount = 1;
        }

        if (new CatalogPrice(offer.CostCredits, offer.CostPoints, offer.PointsType).Times(amount - amount / 6) is not { } total) {
            return;
        }

        Deliver(session, pageId, offer, amount, extraData, total, null, utcNow);
    }

    public bool PurchaseTargeted(GameClient session, CatalogPage page, CatalogOffer offer, int amount, CatalogPrice total,
        Func<IDbConnection, IDbTransaction, bool> claim)
    {
        return CatalogOpen(session) && !ClosedForShutdown(session, offer)
            && amount >= 1 && amount <= TargetedOfferRules.MostPerPurchase(offer)
            && Deliver(session, page.Id, offer, amount, "", total, claim, _clock.GetUtcNow());
    }

    private bool Deliver(GameClient session, int pageId, CatalogOffer offer, int amount, string extraData, CatalogPrice total,
        Func<IDbConnection, IDbTransaction, bool>? claim, DateTimeOffset utcNow)
    {
        if (offer.IsRental && _rentals == null) {
            return false;
        }

        // Bought products are delivered into the loaded inventory; without it nothing is charged.
        if (session.GetHabbo().Inventory is not { } inventory) {
            return false;
        }

        if (session.GetHabbo().Credits < total.Credits || session.GetHabbo().Currencies[total.PointsType] < total.Points) {
            return false;
        }

        var offerId = offer.Id;
        var product = offer.Product;
        var limitedEditionSells = 0u;
        var limitedEditionStack = 0u;

        switch (product.Type) {
            case CatalogProductType.Furni when !offer.IsBundle:
                if (_furniExtraData.Read(session, product, extraData, utcNow) is not { } furniExtraData) {
                    return false;
                }

                extraData = furniExtraData;
                break;
            case CatalogProductType.Pet:
                if (!PetUtility.TryReadPurchase(extraData, out var petName, out _, out _) || _wordFilter.IsFiltered(petName)) {
                    return false;
                }

                break;
            case CatalogProductType.Badge:
                if (_badgeManager.Badges.TryGetValue(product.BadgeCode.ToUpper(), out var definition) && inventory.Badges.HasBadge(definition.Code)) {
                    session.Send(new PurchaseErrorComposer(PurchaseError.Rejected));

                    return false;
                }

                extraData = "";
                break;
            default:
                extraData = "";
                break;
        }

        var stopped = false;
        List<string> attachedBadges = [];

        bool ChargePurchase(Func<IDbConnection, IDbTransaction, bool> deliver)
        {
            var soldOut = false;

            if (!offer.CanPurchase(session.GetHabbo())) {
                return false;
            }

            if (!MayBuy(session, pageId, offerId, offer.LocalizationKey, amount)) {
                stopped = true;

                return false;
            }

            if (!_clubRewards.Charge(session.GetHabbo(), total.Credits, total.Points, total.PointsType, (connection, transaction) =>
            {
                if (!offer.CanPurchase(session.GetHabbo())) {
                    return false;
                }

                if (offer.IsLimited) {
                    if (CatalogLimitedStock.Reserve(connection, transaction, offer.Id) is not { } serial) {
                        soldOut = true;

                        return false;
                    }

                    limitedEditionSells = (uint)serial;
                    limitedEditionStack = offer.LimitedStack;
                }

                if (claim?.Invoke(connection, transaction) == false || !deliver(connection, transaction)) {
                    return false;
                }

                foreach (var code in offer.AttachedBadges) {
                    if (!attachedBadges.Contains(code, StringComparer.OrdinalIgnoreCase) &&
                        _badgeManager.StoreBadge(connection, transaction, session.GetHabbo(), code) is { } stored) {
                        attachedBadges.Add(stored);
                    }
                }

                return true;
            }, ClubRewards.EligibleCatalogPurchase(offer.LocalizationKey))) {
                if (soldOut) {
                    offer.LimitedSells = offer.LimitedStack;
                    SendSoldOut(session);
                }

                return false;
            }

            if (offer.IsLimited) {
                offer.LimitedSells = Math.Max(offer.LimitedSells, limitedEditionSells);
            }

            SendPaid(session, total.Credits, total.Points, total.PointsType);

            return true;
        }

        switch (product.Type) {
            case CatalogProductType.Furni: {
                    List<Item> generatedGenericItems = [];
                    Group? forum = null;

                    if (!offer.IsBundle && product.Definition!.InteractionType == InteractionType.GuildForum &&
                        int.TryParse(extraData, NumberStyles.None, CultureInfo.InvariantCulture, out var groupId)) {
                        _groups.TryGetGroup(groupId, out forum);
                    }

                    if (!ChargePurchase((connection, transaction) =>
                        {
                            generatedGenericItems = offer.IsBundle
                                ? offer.Products.Where(bundled => bundled.Type == CatalogProductType.Furni)
                                    .SelectMany(bundled => FurniDelivery.Create(_itemFactory, connection, transaction, session.GetHabbo(), bundled.Definition!, "", bundled.Amount * amount, 0, 0)).ToList()
                                : FurniDelivery.Create(_itemFactory, connection, transaction, session.GetHabbo(), product.Definition!, extraData,
                                    Math.Max(product.Amount, 1) * amount, limitedEditionSells, limitedEditionStack);

                            if (offer.IsRental) {
                                foreach (var rented in generatedGenericItems) {
                                    rented.Rental = _rentals!.Add(connection, transaction, rented.Id, offer.RentalSeconds);
                                }
                            }

                            if (forum is { ForumEnabled: false }) {
                                _forums.Enable(forum.Id, connection, transaction);
                            }

                            return generatedGenericItems.Count > 0;
                        })) {
                        return false;
                    }

                    foreach (var purchasedItem in generatedGenericItems) {
                        if (inventory.Furniture.AddItem(purchasedItem.ToInventoryItem())) {
                            session.Send(new FurniListNotificationComposer(purchasedItem.Id, offer.IsRental ? 2 : 1));
                        }
                    }

                    if (forum != null) {
                        forum.ForumEnabled = true;
                    }

                    _rewardTracks.Progress(session, RewardTrackActions.BuyFromCatalogue);
                    break;
                }
            case CatalogProductType.Effect: {
                    var habbo = session.GetHabbo();

                    // Effects are loaded at login; without them the bought effect could not be delivered, so nothing is charged.
                    if (habbo.Effects is not { } effects) {
                        return false;
                    }

                    var owned = effects.GetEffectNullable(product.EffectId);
                    AvatarEffect? created = null;

                    if (!ChargePurchase((connection, transaction) =>
                        {
                            if (owned != null) {
                                _avatarEffects.AddQuantity(connection, transaction, owned.Id);
                            }
                            else {
                                created = _avatarEffects.Create(connection, transaction, habbo.Id, product.EffectId, 3600);
                            }

                            return true;
                        })) {
                        return false;
                    }

                    if (created != null) {
                        effects.TryAdd(created);
                    }
                    else {
                        owned!.Quantity++;
                    }

                    session.Send(new AvatarEffectAddedComposer(product.EffectId, 3600));
                    break;
                }
            case CatalogProductType.Bot: {
                    if (!_catalogManager.TryGetBot((uint)product.BotPresetId, out var botPreset)) {
                        session.SendNotification("Oops! There was an error whilst purchasing this bot. It seems that there is no bot data for the bot!");

                        return false;
                    }

                    Bot? bot = null;

                    if (!ChargePurchase((connection, transaction) =>
                        {
                            bot = _botPurchases.Create(connection, transaction, botPreset, session.GetHabbo().Id);

                            return true;
                        })) {
                        return false;
                    }

                    inventory.Bots.AddBot(bot!);
                    session.Send(new BotInventoryComposer(BotInventorySnapshot.Capture(inventory.Bots.Bots.Values)));
                    session.Send(new FurniListNotificationComposer((uint)bot!.Id, 5));
                    break;
                }
            // Builders Club membership days and furni limit, bought from the Memberships pages like Habbo Club. The status goes out at once,
            // which is how the client learns the new expiry and limit.
            case CatalogProductType.BuildersClub:
            case CatalogProductType.BuildersClubAddon: {
                    var habbo = session.GetHabbo();

                    if (_buildersClub is not { } buildersClub || !buildersClub.CanBuy(habbo, product)) {
                        session.Send(new PurchaseErrorComposer(PurchaseError.Unavailable));

                        return false;
                    }

                    if (!ChargePurchase((connection, transaction) => buildersClub.Deliver(connection, transaction, habbo, product))) {
                        return false;
                    }

                    buildersClub.SendStatus(session);
                    break;
                }
            case CatalogProductType.Badge: {
                    string? badge = null;

                    if (!ChargePurchase((connection, transaction) =>
                        (badge = _badgeManager.StoreBadge(connection, transaction, session.GetHabbo(), product.BadgeCode)) != null)) {
                        return false;
                    }

                    _badgeManager.PublishBadge(session.GetHabbo(), badge!);
                    session.Send(new FurniListNotificationComposer(0, 4));
                    break;
                }
            case CatalogProductType.Pet: {
                    if (!PetUtility.TryReadPurchase(extraData, out var petName, out var race, out var color)) {
                        return false;
                    }

                    Pet? pet = null;
                    Item? food = null;

                    if (!ChargePurchase((connection, transaction) =>
                        {
                            pet = PetUtility.CreatePet(connection, transaction, utcNow, session.GetHabbo().Username,
                                session.GetHabbo().Id, petName, product.PetType, race, color);

                            if (pet == null) {
                                return false;
                            }

                            if (_itemManager.Items.TryGetValue(320, out var petFood)) {
                                food = _itemFactory.CreateSingleItemNullable(connection, transaction, petFood, session.GetHabbo(), "");

                                return food != null;
                            }

                            return true;
                        })) {
                        if (!stopped) {
                            session.SendNotification("Oops! There was an error whilst purchasing this pet.");
                        }

                        return false;
                    }

                    inventory.Pets.AddPet(pet!);
                    pet!.RoomId = 0;
                    pet.PlacedInRoom = false;
                    session.Send(new FurniListNotificationComposer((uint)pet.PetId, 3));
                    session.Send(new PetInventoryComposer(PetAppearanceSnapshots.Inventory(inventory.Pets.Pets.Values.ToList())));

                    if (food != null) {
                        inventory.Furniture.AddItem(food.ToInventoryItem());
                        session.Send(new FurniListNotificationComposer(food.Id, 1));
                    }

                    _achievementManager.ProgressAchievement(session, "ACH_PetLover", 1);
                    break;
                }
        }

        foreach (var badgeCode in attachedBadges) {
            _badgeManager.PublishBadge(session.GetHabbo(), badgeCode);
        }

        session.Send(new PurchaseOKComposer(CatalogPurchaseConfirmation.Capture(offer)));
        session.Send(new FurniListUpdateComposer());
        _plugins?.PurchaseCompleted(session.GetHabbo(), new(pageId, offerId, offer.LocalizationKey, amount, total.Credits, total.Points, total.PointsType));

        return true;
    }

    private void EnterRaffle(GameClient session, ILimitedSaleService sales, int pageId, CatalogOffer offer, string extraData, DateTimeOffset utcNow)
    {
        var habbo = session.GetHabbo();

        if (_furniExtraData.Read(session, offer.Product, extraData, utcNow) is not { } furniExtraData) {
            return;
        }

        if (habbo.Credits < offer.CostCredits || habbo.Currencies[offer.PointsType] < offer.CostPoints) {
            session.Send(new PurchaseErrorComposer(habbo.Credits < offer.CostCredits ? PurchaseError.InsufficientCredits : PurchaseError.InsufficientActivityPoints));

            return;
        }

        if (!MayBuy(session, pageId, offer.Id, offer.LocalizationKey, 1)) {
            return;
        }

        RaffleEntryResult result;

        try {
            result = sales.Enter(habbo, offer, furniExtraData);
        }
        catch (MySqlConnector.MySqlException exception) {
            _logger.LogError(exception, "Player {UserId} could not enter the raffle of offer {OfferId}", habbo.Id, offer.Id);
            result = RaffleEntryResult.NotPaid;
        }

        switch (result) {
            case RaffleEntryResult.Entered:
                SendPaid(session, offer.CostCredits, offer.CostPoints, offer.PointsType);
                session.Send(new LtdRaffleEnteredComposer(offer.Definition!.ItemName));
                break;
            case RaffleEntryResult.SoldOut:
                SendSoldOut(session);
                break;
            case RaffleEntryResult.AlreadyEntered:
                session.Send(new PurchaseErrorComposer(PurchaseError.LimitedPurchasesMustWait));
                break;
            case RaffleEntryResult.Closed:
                session.Send(new PurchaseErrorComposer(PurchaseError.LimitedQueueIsBusy));
                break;
            default:
                session.Send(new PurchaseErrorComposer(PurchaseError.Rejected));
                break;
        }
    }

    private static void SendSoldOut(GameClient session)
    {
        session.Send(new LimitedEditionSoldOutComposer());
        session.Send(new CatalogUpdatedComposer());
    }

    private static void SendPaid(GameClient session, int credits, int points, int pointsType)
    {
        var habbo = session.GetHabbo();

        if (credits > 0) {
            session.Send(new CreditBalanceComposer(habbo.Credits));
        }

        if (points > 0) {
            session.Send(new HabboActivityPointNotificationComposer(habbo.Currencies[pointsType], -points, pointsType));
        }
    }

    private bool CatalogOpen(GameClient session)
    {
        if (_settingsManager.TryGetValue("catalog.enabled") == "1") {
            return true;
        }

        session.SendNotification("The hotel managers have disabled the catalogue");

        return false;
    }

    private bool ClosedForShutdown(GameClient session, CatalogOffer offer)
    {
        if (_plannedShutdown?.IsPending != true || !offer.Products.Any(bought => bought.Type is CatalogProductType.Furni
                or CatalogProductType.BuildersClub or CatalogProductType.BuildersClubAddon)) {
            return false;
        }

        session.Send(new PurchaseErrorComposer(PurchaseError.Unavailable));

        return true;
    }

    // The plugins are asked after the hotel's own checks and before any currency is taken. A stopped purchase ends the buy dialog like a refused one.
    private bool MayBuy(GameClient session, int pageId, int offerId, string offerName, int amount)
    {
        if (_plugins?.Purchasing(session.GetHabbo(), pageId, offerId, offerName, amount) != false) {
            return true;
        }

        session.Send(new PurchaseErrorComposer(PurchaseError.Rejected));

        return false;
    }

    // Only read when a plugin answers the question. BuyCatalog checks again under the wallet lock.
    private bool WouldSellHabbicon(Habbo habbo, CatalogOffer offer, int habbiconId) =>
        _plugins?.Asks(PluginQuestion.Purchasing) == true && !habbo.WalletClosed
        && offer.CostCredits >= 0 && offer.CostPoints >= 0 && ActivityPointType.IsValid(offer.PointsType)
        && habbo.Credits >= offer.CostCredits && habbo.Currencies[offer.PointsType] >= offer.CostPoints
        && _habbicons.Load(habbo.Id).RequireItem(habbiconId).State == HabbiconState.NotOwned;

    private void PurchaseClubOffer(GameClient session, int pageId, int offerId, DateTimeOffset utcNow)
    {
        var habbo = session.GetHabbo();
        DateTimeOffset? expiry = null;

        // A purchase runs only for an offer that the hotel would sell when the plugins are asked, so every purchase was asked about.
        if (_catalogManager.TryGetClubOffer(offerId, out var offer) && ClubMembershipService.WouldSell(habbo, offer, gift: false)) {
            if (!MayBuy(session, pageId, offer.Id, offer.Name, 1)) {
                return;
            }

            expiry = _clubMemberships.Purchase(habbo, offer);
        }

        // A purchase only happened for a found offer, so either check alone means nothing was bought.
        if (expiry == null || offer == null) {
            session.Send(new PurchaseErrorComposer(PurchaseError.Unavailable));

            return;
        }

        if (offer.Credits > 0) {
            session.Send(new CreditBalanceComposer(habbo.Credits));
        }

        if (offer.Points > 0) {
            session.Send(new HabboActivityPointNotificationComposer(habbo.Currencies[offer.PointsType], -offer.Points, offer.PointsType));
        }

        session.Send(new PurchaseOKComposer());
        _plugins?.PurchaseCompleted(habbo, new(pageId, offer.Id, offer.Name, 1, offer.Credits, offer.Points, offer.PointsType));
        var membershipEnd = expiry.Value;
        // The client caches offers; resend them so the next confirmation shows the new end date.
        session.Send(new HabboClubOffersComposer(ClubOfferSnapshotFactory.Capture(_catalogManager.ClubOffers, ClubWindow, membershipEnd, utcNow)));
        session.Send(new ScrSendUserInfoComposer(ClubStatusSnapshot.Capture(habbo.Access, ClubStatusSnapshot.PurchaseResponse)));
        _achievementManager.ProgressAchievement(session, ClubAchievement.Group, offer.Days);
    }
}
