namespace Plus.HabboHotel.Catalog;

/// <summary>The offers that furnidata names for renting, extending and buying out one furni.</summary>
public interface ICatalogRentOffers
{
    CatalogOffer? ForRent(string itemName, bool isWall);
    CatalogOffer? ForBuyout(string itemName, bool isWall);
}

public sealed class CatalogRentOffers(ICatalogManager catalog) : ICatalogRentOffers
{
    private sealed record Index(int Revision, Dictionary<(string ItemName, bool IsWall), CatalogOffer> Rent, Dictionary<(string ItemName, bool IsWall), CatalogOffer> Sale);

    private Index? _index;

    public CatalogOffer? ForRent(string itemName, bool isWall) => Current().Rent.GetValueOrDefault((itemName.ToLowerInvariant(), isWall));

    public CatalogOffer? ForBuyout(string itemName, bool isWall) =>
        Current().Sale.GetValueOrDefault((itemName.ToLowerInvariant(), isWall)) is { } offer && CatalogFurnidata.SellsOnlyThisFurni(offer) ? offer : null;

    private Index Current()
    {
        var revision = catalog.Revision;

        if (Volatile.Read(ref _index) is { } index && index.Revision == revision) {
            return index;
        }

        var pages = catalog.Pages.ToList();
        index = new(revision, CatalogFurnidata.OffersByFurni(pages, CatalogModes.Normal, rentals: true), CatalogFurnidata.OffersByFurni(pages, CatalogModes.Normal));
        Volatile.Write(ref _index, index);

        return index;
    }
}
