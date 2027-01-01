using Dapper;
using Plus.Database;

namespace Plus.HabboHotel.Catalog;

/// <summary>The offers that are sold in another way than at once and for good.</summary>
/// <param name="RentalSeconds">How long one payment rents the furni of a rent offer.</param>
public sealed record CatalogOfferTerms(IReadOnlyDictionary<int, int> RentalSeconds)
{
    public static readonly CatalogOfferTerms None = new(new Dictionary<int, int>());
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

        return new(rentals.ToDictionary(row => row.OfferId, row => row.PeriodSeconds));
    }
}
