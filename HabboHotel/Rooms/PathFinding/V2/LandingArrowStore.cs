using Dapper;
using Plus.Database;

namespace Plus.HabboHotel.Rooms.PathFinding;

internal static class LandingArrowStore
{
    internal static uint LinkedItem(IDatabase database, uint id)
    {
        using var connection = database.Connection();

        return connection.QuerySingleOrDefault<uint?>(
            "SELECT `tele_two_id` FROM `room_items_tele_links` WHERE `tele_one_id` = @id LIMIT 1", new { id }) ?? 0;
    }

    internal static uint ItemRoom(IDatabase database, uint id)
    {
        using var connection = database.Connection();

        return connection.QuerySingleOrDefault<uint?>(
            "SELECT `room_id` FROM `items` WHERE `id` = @id LIMIT 1", new { id }) ?? 0;
    }
}
