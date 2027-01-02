using Dapper;
using Plus.Database;
using Plus.HabboHotel.Catalog.LimitedSales;

namespace Plus.HabboHotel.Catalog;

/// <summary>The offers that are sold in another way than at once and for good.</summary>
/// <param name="RentalSeconds">How long one payment rents the furni of a rent offer.</param>
/// <param name="Releases">When the limited offers come into the shop.</param>
public sealed record CatalogOfferTerms(IReadOnlyDictionary<int, int> RentalSeconds, IReadOnlyDictionary<int, LimitedRelease> Releases)
{
    public static readonly CatalogOfferTerms None = new(new Dictionary<int, int>(), new Dictionary<int, LimitedRelease>());
}

public interface ICatalogOfferTermsStore
{
    Task<CatalogOfferTerms> Load();
}

public sealed class CatalogOfferTermsStore(IDatabase database) : ICatalogOfferTermsStore
{
    public async Task<CatalogOfferTerms> Load()
    {
        using var connection = database.Connection();
        var rentals = await connection.QueryAsync<(int OfferId, int PeriodSeconds)>("SELECT offer_id, period_seconds FROM catalog_offer_rentals");

        var releases = await connection.QueryAsync<(int OfferId, long ReleasedAt, long? RaffleSeconds, long IsDrawn)>(
            "SELECT offer_id, TIMESTAMPDIFF(SECOND, '1970-01-01', released_at), CAST(LEAST(raffle_seconds, 86400) AS SIGNED), drawn_at IS NOT NULL FROM catalog_offer_limited WHERE released_at IS NOT NULL");

        return new(rentals.ToDictionary(row => row.OfferId, row => row.PeriodSeconds), releases.ToDictionary(row => row.OfferId, row => new LimitedRelease(
            DateTimeOffset.FromUnixTimeSeconds(row.ReleasedAt), (int?)row.RaffleSeconds, row.IsDrawn != 0)));
    }
}
