using System.Data;
using Dapper;

namespace Plus.HabboHotel.Subscriptions;

internal static class ClubLifecycleStore
{
    internal static void SaveLook(IDbConnection connection, int id, string look)
    {
        connection.Execute("UPDATE users SET look = @look WHERE id = @id", new { id, look });
    }

    internal static void ApplyRoomLimits(IDbConnection connection, int id, int limit, bool club)
    {
        connection.Execute("UPDATE rooms SET users_max = LEAST(users_max, @limit), allow_hidewall = IF(@club, allow_hidewall, 0), " +
            "wallthick = IF(@club, wallthick, 0), floorthick = IF(@club, floorthick, 0) WHERE owner = @id",
            new { id, limit, club });
    }
}
