using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using Plus.Communication.Packets.Outgoing.Catalog;
using Plus.Communication.Packets.Outgoing.Inventory.Furni;
using Plus.Communication.Packets.Outgoing.Inventory.Purse;
using Plus.Communication.Packets.Outgoing.Notifications;
using Plus.Core.Settings;
using Plus.Database;
using Plus.HabboHotel.Badges;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Subscriptions;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.Authentication;
using Plus.Plugins;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Catalog.LimitedSales;

/// <summary>Seconds until the next limited offer, or the page and the offer that came into the shop.</summary>
public sealed record LimitedOfferNews(int SecondsLeft, int PageId, int OfferId, string ProductType)
{
    public static readonly LimitedOfferNews None = new(0, -1, -1, "");
}

public enum RaffleOutcome : byte
{
    Won = 0,
    Lost = 1,
    Cancelled = 2,
    Failed = 3
}

[Singleton]
public interface ILimitedSaleService
{
    LimitedPhase PhaseOf(CatalogOffer offer);

    /// <summary>Takes the price and the entry in one step. Only the phase Raffle accepts entries.</summary>
    RaffleEntryResult Enter(Habbo habbo, CatalogOffer offer, string extraData);

    LimitedOfferNews News(Habbo habbo);

    /// <summary>One round: announces releases, draws the raffles that closed, and hands over the furni or the money.</summary>
    void Advance();
}

public sealed class LimitedSaleService(ILimitedRaffleStore store, IDatabase database, ICatalogManager catalog, IClubRewards wallet, IGameClientManager clients,
    IAccountSessionGate accounts, IItemDataManager definitions, IBadgeManager badges, ISettingsManager settings, TimeProvider clock,
    ILogger<LimitedSaleService> logger, IGamePlugins? plugins = null) : ILimitedSaleService
{
    private const int MostRaffleSeconds = 86_400;
    private const int MostAnnouncedHours = 8_760;

    private sealed record Offers(int Revision, IReadOnlyDictionary<int, CatalogOffer> ById);

    private readonly Lock _round = new();
    // The offers with players that wait for a draw. Read from the database in the first round.
    private readonly ConcurrentDictionary<int, bool> _waiting = new();
    private bool _isStarted;
    private bool _mustSettle = true;
    private DateTimeOffset _lastRound;
    private Offers? _offers;

    public LimitedPhase PhaseOf(CatalogOffer offer)
    {
        if (offer.Release is not { } release) {
            return LimitedPhase.Open;
        }

        var phase = release.PhaseAt(clock.GetUtcNow(), HotelRaffleSeconds);

        return phase != LimitedPhase.Waiting && !LimitedRelease.CanRaffle(offer) ? LimitedPhase.Open : phase;
    }

    private int HotelRaffleSeconds => Setting("catalog.limited.raffle_seconds", 60, MostRaffleSeconds);

    private int Setting(string name, int usual, int most) =>
        int.TryParse(settings.GetOptionalValue(name), NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? Math.Min(value, most) : usual;

    public RaffleEntryResult Enter(Habbo habbo, CatalogOffer offer, string extraData)
    {
        if (PhaseOf(offer) != LimitedPhase.Raffle) {
            return RaffleEntryResult.Closed;
        }

        var result = RaffleEntryResult.NotPaid;
        var entry = new RaffleEntry(offer.Id, habbo.Id, offer.Definition!.Id, extraData, offer.CostCredits, offer.CostPoints, offer.PointsType, clock.GetUtcNow());
        // Before the payment: a round that runs in between must not overlook the entry.
        _waiting[offer.Id] = true;

        // Money that may come back is not spending yet. It counts for the payday when the player wins.
        var paid = wallet.Charge(habbo, entry.Credits, entry.Points, entry.PointsType, (connection, transaction) =>
        {
            result = store.Enter(connection, transaction, entry);

            return result == RaffleEntryResult.Entered;
        }, kickbackEligible: false);

        return paid || result != RaffleEntryResult.Entered ? result : RaffleEntryResult.NotPaid;
    }

    public LimitedOfferNews News(Habbo habbo)
    {
        var now = clock.GetUtcNow();
        var announced = TimeSpan.FromHours(Setting("catalog.limited.announced_hours", 24, MostAnnouncedHours));
        var offers = Released().Values.Where(offer => offer.Enabled).Select(offer => (Offer: offer, offer.Release!.At, Page: PageFor(habbo, offer.Id)))
            .Where(found => found.Page != null).ToList();
        var newest = offers.Where(found => found.At <= now && now < found.At + announced && found.Offer.LimitedSells < found.Offer.LimitedStack)
            .OrderByDescending(found => found.At).FirstOrDefault();

        if (newest.Offer != null) {
            return new(0, newest.Page!.Id, newest.Offer.Id, newest.Offer.Product.Type == CatalogProductType.Furni ? newest.Offer.Definition!.ItemName : newest.Offer.LocalizationKey);
        }

        var next = offers.Where(found => found.At > now).Select(found => (found.At - now).TotalSeconds).DefaultIfEmpty().Min();

        return next > 0 ? LimitedOfferNews.None with { SecondsLeft = (int)Math.Min(Math.Ceiling(next), int.MaxValue) } : LimitedOfferNews.None;
    }

    private CatalogPage? PageFor(Habbo habbo, int offerId) =>
        catalog.Pages.FirstOrDefault(page => !page.IsBuildersClub && page.Offers.ContainsKey(offerId) && page.CanOpen(habbo));

    private IReadOnlyDictionary<int, CatalogOffer> Released()
    {
        var revision = catalog.Revision;

        if (Volatile.Read(ref _offers) is not { } offers || offers.Revision != revision) {
            offers = new(revision, catalog.Pages.SelectMany(page => page.Offers.Values).Where(offer => offer.Release != null).DistinctBy(offer => offer.Id).ToDictionary(offer => offer.Id));
            Volatile.Write(ref _offers, offers);
        }

        return offers.ById;
    }

    public void Advance()
    {
        lock (_round) {
            var now = clock.GetUtcNow();
            var offers = Released();

            if (!_isStarted) {
                foreach (var offerId in store.Waiting()) {
                    _waiting[offerId] = true;
                }

                (_isStarted, _lastRound) = (true, now);
            }

            if (offers.Values.Any(offer => offer.Enabled && offer.Release!.At > _lastRound && offer.Release.At <= now)) {
                clients.SendPacket(new CatalogUpdatedComposer());
            }

            _lastRound = now;

            foreach (var offer in offers.Values.Where(offer => offer.Enabled && PhaseOf(offer) is var phase &&
                         (phase == LimitedPhase.Drawing || phase == LimitedPhase.Open && !offer.Release!.IsDrawn && _waiting.ContainsKey(offer.Id)))) {
                Attempt(offer.Id, () => Draw(offer, now));
            }

            foreach (var offerId in _waiting.Keys.Where(offerId => !offers.TryGetValue(offerId, out var offer) || !offer.Enabled)) {
                Attempt(offerId, () => Cancel(offerId));
            }

            if (_mustSettle) {
                _mustSettle = false;

                foreach (var entry in store.Decided()) {
                    if (!Attempt(entry.OfferId, () => Settle(entry, now))) {
                        _mustSettle = true;
                    }
                }
            }
        }
    }

    private bool Attempt(int offerId, Func<bool> step)
    {
        try {
            return step();
        }
        catch (Exception exception) {
            logger.LogError(exception, "A step in the raffle of offer {OfferId} failed; the next round tries again", offerId);

            return false;
        }
    }

    private bool Draw(CatalogOffer offer, DateTimeOffset now)
    {
        if (store.Draw(offer.Id, now, Shuffle) is { } sold) {
            offer.LimitedSells = Math.Max(offer.LimitedSells, sold);
        }

        offer.Release!.IsDrawn = true;
        _waiting.TryRemove(offer.Id, out _);
        _mustSettle = true;

        return true;
    }

    internal static int[] Shuffle(int[] players)
    {
        RandomNumberGenerator.Shuffle(players.AsSpan());

        return players;
    }

    private bool Cancel(int offerId)
    {
        store.Cancel(offerId);
        _waiting.TryRemove(offerId, out _);
        _mustSettle = true;

        return true;
    }

    private bool Settle(RaffleEntry entry, DateTimeOffset now)
    {
        // A login waits here, so it loads the wallet and the inventory before or after this step.
        using (accounts.Enter(entry.UserId)) {
            var client = clients.GetClientByUserId(entry.UserId);
            var definition = entry.State == RaffleState.Won ? definitions.Items.GetValueOrDefault(entry.FurnitureId) : null;

            return definition != null ? HandOver(entry, definition, client, now) : PayBack(entry, client);
        }
    }

    private bool HandOver(RaffleEntry entry, ItemDefinition definition, GameClient? client, DateTimeOffset now)
    {
        var offer = Released().GetValueOrDefault(entry.OfferId);
        var codes = offer?.AttachedBadges.Where(code => badges.Badges.TryGetValue(code.ToUpperInvariant(), out var badge) && badge.RequiredRight.Length == 0).ToList() ?? [];

        if (store.HandOver(entry, definition, codes, now) is not { } prize) {
            return true;
        }

        if (client?.GetHabbo() is not { Inventory: { } inventory } habbo) {
            return true;
        }

        if (inventory.Furniture.AddItem(prize.Item.ToInventoryItem())) {
            client.Send(new FurniListNotificationComposer(prize.Item.Id, 1));
        }

        foreach (var code in prize.BadgeCodes) {
            badges.PublishBadge(habbo, code);
        }

        client.Send(new LtdRaffleResultComposer(definition.ItemName, RaffleOutcome.Won));
        client.Send(new FurniListUpdateComposer());

        if (offer != null && PageFor(habbo, offer.Id) is { } page) {
            plugins?.PurchaseCompleted(habbo, new(page.Id, offer.Id, offer.LocalizationKey, 1, entry.Credits, entry.Points, entry.PointsType));
        }

        return true;
    }

    private bool PayBack(RaffleEntry entry, GameClient? client)
    {
        if (client?.GetHabbo() is not { } habbo) {
            return store.PayBack(entry);
        }

        if (!WalletTransaction.Apply(database, habbo, entry.Credits, entry.Points, entry.PointsType, (connection, transaction) => store.Settle(connection, transaction, entry))) {
            return false;
        }

        if (entry.Credits > 0) {
            client.Send(new CreditBalanceComposer(habbo.Credits));
        }

        if (entry.Points > 0) {
            client.Send(new HabboActivityPointNotificationComposer(habbo.Currencies[entry.PointsType], entry.Points, entry.PointsType));
        }

        client.Send(new LtdRaffleResultComposer(definitions.Items.GetValueOrDefault(entry.FurnitureId)?.ItemName ?? "", entry.State switch
        {
            RaffleState.Won => RaffleOutcome.Failed,
            RaffleState.Lost => RaffleOutcome.Lost,
            _ => RaffleOutcome.Cancelled
        }));

        return true;
    }
}
