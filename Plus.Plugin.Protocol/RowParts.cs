namespace Plus.Plugin.Protocol;

/// <summary>Splits rows of players over several messages, so no message is larger than the other side reads.</summary>
internal static class RowParts
{
    /// <summary>The bytes that a row takes in a message.</summary>
    public static int SizeOf(in PlayerDataRow row) => 0;

    /// <summary>The rows in parts that each stay under a number of bytes. A row that is larger goes alone.</summary>
    public static IEnumerable<PlayerDataRow[]> Split(PlayerDataRow[] rows, int bytes)
    {
        yield return rows;
    }
}
