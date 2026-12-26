using System.Collections.Immutable;

namespace Plus.HabboHotel.Items.DataFormat;

/// <summary>A mannequin. It is stored as text with the char 5 as separator: gender, figure and outfit name. The client gets them as a map.</summary>
public sealed class MannequinDataFormat : LegacyDataFormat
{
    private const char Separator = (char)5;

    public override FurniDataStructure StructureType => FurniDataStructure.Map;

    /// <summary>Without a stored outfit it sends the plain one: the client cannot open a mannequin without a gender and a figure.</summary>
    public ImmutableArray<KeyValuePair<string, string>> WireMap()
    {
        var fields = Data.Split(Separator);
        var stored = fields.Length > 1;

        return
        [
            new("GENDER", stored ? fields[0].ToUpperInvariant() : "M"),
            new("FIGURE", stored ? fields[1].Trim('.') : MannequinOutfit.Plain),
            new("OUTFIT_NAME", fields.Length > 2 ? fields[2] : "")
        ];
    }
}
