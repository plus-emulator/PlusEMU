using System.Data;
using Dapper;

namespace Plus.HabboHotel.Rooms.Chat.Commands;

internal static class CommandLogStore
{
    internal static void Log(IDbConnection connection, int userId, string data, string? machineId, DateTime timestamp) =>
        connection.Execute("INSERT INTO logs_client_staff (user_id,data_string,machine_id,`timestamp`) VALUES (@userId,@data,@machineId,@timestamp)",
            new { userId, data, machineId = machineId ?? string.Empty, timestamp });
}
