using System.Collections.Immutable;

namespace Plus.HabboHotel.Items.DataFormat;

/// <summary>
/// A love lock. An open one stores its state. A locked one is stored as text with the char 5 as separator: state 1, both names, both figures
/// and the date. The client gets the fields as a string array.
/// </summary>
public sealed class LoveLockDataFormat : LegacyDataFormat
{
    private const char Separator = (char)5;

    public override FurniDataStructure StructureType => FurniDataStructure.StringArray;

    public ImmutableArray<string> WireValues() => Data.Length == 0 ? ["0"] : [.. Data.Split(Separator)];
}
