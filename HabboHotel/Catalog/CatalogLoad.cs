namespace Plus.HabboHotel.Catalog;

public sealed record CatalogLoad(int Revision, ICollection<CatalogPage> Pages);
