using Microsoft.Extensions.Logging;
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
    public LimitedPhase PhaseOf(CatalogOffer offer) => throw new NotImplementedException();
    public RaffleEntryResult Enter(Habbo habbo, CatalogOffer offer, string extraData) => throw new NotImplementedException();
    public LimitedOfferNews News(Habbo habbo) => throw new NotImplementedException();
    public void Advance() => throw new NotImplementedException(string.Join(' ', store, database, catalog, wallet, clients, accounts, definitions, badges, settings, clock, logger, plugins));

    internal static int[] Shuffle(int[] players) => throw new NotImplementedException();
}
