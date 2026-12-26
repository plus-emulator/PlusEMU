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
        var (gender, figure) = Outfit(Data);

        return
        [
            new("GENDER", gender),
            new("FIGURE", figure),
            new("OUTFIT_NAME", Data.Split(Separator).ElementAtOrDefault(2) ?? "")
        ];
    }

    public static (string Gender, string Figure) Outfit(string stored)
    {
        var fields = stored.Split(Separator);

        return fields.Length > 1 ? (fields[0].ToUpperInvariant(), fields[1].Trim('.')) : ("M", MannequinOutfit.Plain);
    }
}
