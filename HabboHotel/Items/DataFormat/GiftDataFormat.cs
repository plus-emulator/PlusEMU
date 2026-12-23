using System.Collections.Immutable;

namespace Plus.HabboHotel.Items.DataFormat;

/// <summary>
/// A gift. It is stored as text with the char 5 as separator: recipient, message, sender id, content definition id, sprite id, box id, ribbon id,
/// then the sender name, the sender figure and the product code, a 1 when the sender is staff, and a 1 when the sender is hidden. Older gifts
/// stop after the ribbon id. The client gets a map of the message and the sender. The name and figure of a hidden sender stay on the server.
/// The product code stays there too, because the client reads that key as the numeric furni type id and would lose the gift's name and icon.
/// </summary>
public sealed class GiftDataFormat : LegacyDataFormat
{
    private const char Separator = (char)5;

    public override FurniDataStructure StructureType => FurniDataStructure.Map;

    public ImmutableArray<KeyValuePair<string, string>> WireMap()
    {
        var fields = Data.Split(Separator);
        var showsSender = fields.Length <= 11 || fields[11] != "1";
        var map = ImmutableArray.CreateBuilder<KeyValuePair<string, string>>(6);

        map.Add(new("MESSAGE", fields.Length > 1 ? fields[1] : ""));
        map.Add(new("EXTRA_PARAM", ""));

        if (showsSender && fields.Length > 8 && fields[8].Length > 0) {
            map.Add(new("PURCHASER_FIGURE", fields[8]));
        }

        map.Add(new("state", "0"));

        if (showsSender && fields.Length > 7 && fields[7].Length > 0) {
            map.Add(new("PURCHASER_NAME", fields[7]));
        }

        if (fields.Length > 10 && fields[10] == "1") {
            map.Add(new("TRUSTED_SENDER", "true"));
        }

        return map.ToImmutable();
    }
}
