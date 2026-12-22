namespace Plus.HabboHotel.Catalog;

/// <summary>What the gift window offers. The default boxes are free; every other box has one price in credits.</summary>
internal static class GiftWrapping
{
    public const int Price = 1;

    public static readonly int[] PaidBoxes = [3372, 3373, 3374, 3375, 3376, 3377, 3378, 3379, 3380, 3381];
    public static readonly int[] BoxTypes = [0, 1, 2, 3, 4, 5, 6, 8];
    public static readonly int[] RibbonTypes = [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10];
    public static readonly int[] DefaultBoxes = [187, 188, 189, 190, 191, 192, 193];

    /// <summary>The credits the wrapping costs, or null when the gift window does not offer it.</summary>
    public static int? PriceOf(int spriteId, int boxType, int ribbonType)
    {
        if (DefaultBoxes.Contains(spriteId)) {
            return boxType == 0 && ribbonType == 0 ? 0 : null;
        }

        return PaidBoxes.Contains(spriteId) && BoxTypes.Contains(boxType) && RibbonTypes.Contains(ribbonType) ? Price : null;
    }
}
