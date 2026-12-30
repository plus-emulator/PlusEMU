using System.Data;
using Dapper;
using Plus.Database;

namespace Plus.HabboHotel.Navigator;

internal readonly struct NavigatorFavoriteStore(IDatabase database) : IDisposable
{
    private readonly IDbConnection _connection = database.Connection();

    internal string? FindRoomModel(uint roomId) =>
        _connection.QuerySingleOrDefault<string?>(
            "SELECT rooms.model_name FROM rooms INNER JOIN users ON users.id=rooms.owner WHERE rooms.id=@roomId LIMIT 1",
            new { roomId });

    internal void Add(int userId, uint roomId) =>
        _connection.Execute("INSERT INTO user_favorites (user_id, room_id) VALUES (@userId, @roomId)", new { userId, roomId });

    internal void Remove(int userId, uint roomId) =>
        _connection.Execute("DELETE FROM user_favorites WHERE user_id=@userId AND room_id=@roomId LIMIT 1", new { userId, roomId });

    public void Dispose() => _connection.Dispose();
}
