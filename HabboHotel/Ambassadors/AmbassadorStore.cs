using System.Data;
using Dapper;

namespace Plus.HabboHotel.Ambassadors;

internal static class AmbassadorStore
{
    internal static Task LogWarning(IDbConnection connection, int userId, string targetName, string message, DateTime timestamp) =>
        connection.ExecuteAsync("INSERT INTO `ambassador_logs` (`user_id`,`target`,`sanctions_type`,`timestamp`) VALUES (@user_id,@target_name,@sanctions_type,@timestamp)",
            new { user_id = userId, target_name = targetName, sanctions_type = message, timestamp });
}
