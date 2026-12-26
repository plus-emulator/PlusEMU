namespace Plus.HabboHotel.Items;

/// <summary>A mannequin has only clothes. The head, hair and face of a player never go to it or come from it.</summary>
public static class MannequinOutfit
{
    public const string Plain = "ch-210-1321.lg-285-92";

    private static readonly HashSet<string> Clothing = new(StringComparer.Ordinal) { "ca", "cc", "ch", "lg", "sh", "wa" };

    public static string ClothesOf(string figure) => string.Join('.', Parts(figure).Where(IsClothing));

    /// <summary>Takes off all clothes of the player and puts on those of the mannequin.</summary>
    public static string Wear(string look, string outfit) => string.Join('.', Parts(look).Where(part => !IsClothing(part)).Concat(Parts(outfit).Where(IsClothing)));

    private static string[] Parts(string figure) => figure.Split('.', StringSplitOptions.RemoveEmptyEntries);

    private static bool IsClothing(string part) => Clothing.Contains(part.Split('-')[0]);
}
