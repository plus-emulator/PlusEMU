using Microsoft.Extensions.Logging;
using Plus.HabboHotel.Catalog;
using Plus.HabboHotel.Items;
using Plus.Plugin.Protocol;
using Plus.Plugins.Purge;

namespace Plus.Plugins;

internal sealed partial class HotelPluginEnvironment
{
    /// <summary>Adds the furniture rows of plugins, or null in a hotel that takes no rows from plugins.</summary>
    public PluginFurnitureRows? FurnitureRows { get; init; }

    public PluginPurge? Purge { get; init; }

    public ICatalogManager? Catalog { get; init; }

    public void FurniAdded(IReadOnlyCollection<string> names)
    {
        if (Items != null) {
            ItemDataManager.RefreshInteractions(Items.Items.Values, names);
        }

        var wanted = names.ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var room in Rooms?.GetRooms() ?? []) {
            try {
                room.RunOutsidePass(() =>
                {
                    var placed = room.GetRoomItemHandler().GetFloor.Where(item => wanted.Contains(item.Definition.InteractionName)).ToList();

                    // A reload of the furniture gives new definition objects that placed furni do not see, so their own definitions change too.
                    ItemDataManager.RefreshInteractions(placed.Select(item => item.Definition).Distinct(), names);

                    foreach (var ball in placed.Where(item => item.Definition.InteractionType == InteractionType.Football)) {
                        room.GetSoccer().AddBall(ball);
                    }
                });
            }
            catch (Exception e) {
                _loggers.CreateLogger<HotelPluginEnvironment>().LogError(e, "The new plugin balls could not be made balls in room {Room}", room.Id);
            }
        }
    }

    public RegistrationOutcome AddFurniRow(PluginInstallation plugin, FurniRowSpec row)
    {
        if (FurnitureRows == null) {
            return new(false, "This hotel takes no furniture rows from plugins.", "");
        }

        if (FurnitureRows.Add(plugin, row) is not { } added) {
            return new(true, "", "exists");
        }

        (Items as ItemDataManager)?.Add(added);

        return new(true, "", "added");
    }
}
