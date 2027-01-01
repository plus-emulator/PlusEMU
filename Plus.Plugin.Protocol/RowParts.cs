using System.Text;

namespace Plus.Plugin.Protocol;

/// <summary>Splits rows over several messages, so no message is larger than the other side reads.</summary>
internal static class RowParts
{
    /// <summary>The bytes of a message around its rows, with room to spare.</summary>
    private const int Envelope = 64;

    /// <summary>The bytes that a row takes in a message.</summary>
    public static int SizeOf(in PlayerDataRow row)
    {
        var size = 11;

        foreach (var cell in row.Cells ?? []) {
            size += 12 + Encoding.UTF8.GetByteCount(cell.Text ?? "");
        }

        return size;
    }

    /// <summary>The bytes that a page takes in a message.</summary>
    public static int SizeOf(in CatalogPageRow page) => 25 + Encoding.UTF8.GetByteCount(page.Caption) + Encoding.UTF8.GetByteCount(page.RequiredPermission) + page.Texts.Sum(text => 4 + Encoding.UTF8.GetByteCount(text));

    public static IEnumerable<PlayerDataRow[]> Split(PlayerDataRow[] rows, int bytes) => Split(rows, bytes, row => SizeOf(row));

    /// <summary>The rows in parts that each stay under a number of bytes. A row that is larger goes alone.</summary>
    public static IEnumerable<T[]> Split<T>(T[] rows, int bytes, Func<T, int> sizeOf)
    {
        var from = 0;
        var size = Envelope;

        for (var i = 0; i < rows.Length; i++) {
            var next = sizeOf(rows[i]);

            if (i > from && size + next > bytes) {
                yield return rows[from..i];
                from = i;
                size = Envelope;
            }

            size += next;
        }

        if (from < rows.Length) {
            yield return from == 0 ? rows : rows[from..];
        }
    }
}
