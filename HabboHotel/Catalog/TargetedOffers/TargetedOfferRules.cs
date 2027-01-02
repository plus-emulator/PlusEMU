namespace Plus.HabboHotel.Catalog.TargetedOffers;

public static class TargetedOfferRules
{
    /// <summary>
    /// The most of an offer that one purchase sells, or 0 when a targeted offer cannot sell it. One purchase creates at most 100 furni,
    /// but an offer that has more than 100 furni by itself still sells once at a time.
    /// </summary>
    public static int MostPerPurchase(CatalogOffer offer)
    {
        if (offer.IsRental) {
            return 0;
        }

        // The offer window has no input for a pet name, a group, a trophy text or a badge.
        if (offer.Products.Any(product => product.Type is CatalogProductType.Pet or CatalogProductType.Habbicon
                || product.Type == CatalogProductType.Furni && CatalogFurniExtraData.NeedsBuyerInput(product.Definition!.InteractionType))) {
            return 0;
        }

        if (offer.Product.Type != CatalogProductType.Furni || offer.IsLimited) {
            return 1;
        }

        var furniPerOffer = offer.Products.Where(product => product.Type == CatalogProductType.Furni).Sum(product => Math.Max(product.Amount, 1));

        return Math.Max(CatalogPurchaseService.MostPerPurchase / furniPerOffer, 1);
    }
}
