using System.Data;
using Plus.Database;
using Plus.Plugin.Protocol;

namespace Plus.Plugins;

/// <summary>Adds the furniture rows that plugins declare to the table <c>furniture</c>.</summary>
internal sealed class PluginFurnitureRows(IDatabase database)
{
    /// <summary>Adds the row when the hotel has no furni with its item name, and returns the new row. Null when the name is taken.</summary>
    public DataTable? Add(FurniRowSpec row) => throw new NotImplementedException();
}
