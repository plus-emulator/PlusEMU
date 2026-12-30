using System.Data;
using Dapper;
using Plus.Database;

namespace Plus.HabboHotel.Navigator;

internal readonly struct NavigatorStore(IDatabase database) : IDisposable
{
    private readonly IDbConnection _connection = database.Connection();

    internal Task<IEnumerable<CategoryRow>> LoadCategories() =>
        _connection.QueryAsync<CategoryRow>("SELECT id, category, category_identifier AS CategoryIdentifier, public_name AS PublicName, COALESCE(required_permission, '') AS RequiredPermission, view_mode AS ViewMode, category_type AS CategoryType, search_allowance AS SearchAllowance, order_id AS OrderId FROM navigator_categories WHERE enabled = TRUE ORDER BY id");

    internal Dictionary<uint, FeaturedRoom> LoadPublics() => _connection
        .Query<FeaturedRoom>("SELECT room_id AS RoomId, caption, description, image_url AS Images FROM navigator_publics WHERE enabled = TRUE ORDER BY order_num")
        .ToDictionary(room => (uint)room.RoomId);

    internal void AddPublic(uint roomId, string caption, string description) =>
        _connection.Execute(
            """
            INSERT INTO navigator_publics (room_id, caption, description, image_url, order_num, enabled)
            SELECT @roomId, @caption, @description, '', COALESCE(MAX(order_num), 0) + 1, TRUE FROM navigator_publics
            ON DUPLICATE KEY UPDATE caption = VALUES(caption), description = VALUES(description), order_num = VALUES(order_num), enabled = TRUE
            """,
            new { roomId, caption, description });

    internal void RemovePublic(uint roomId) =>
        _connection.Execute("DELETE FROM navigator_publics WHERE room_id = @roomId", new { roomId });

    internal void SaveHomeRoom(int userId, uint roomId)
    {
        var updated = _connection.Execute(
            "UPDATE users_settings SET home_room = @roomId WHERE user_id = @userId LIMIT 1",
            new { roomId, userId });

        if (updated != 1) {
            throw new DBConcurrencyException($"Settings for user {userId} no longer exist.");
        }
    }

    public void Dispose() => _connection.Dispose();

    internal sealed class CategoryRow
    {
        public int Id { get; set; }
        public string Category { get; set; } = string.Empty;
        public string CategoryIdentifier { get; set; } = string.Empty;
        public string PublicName { get; set; } = string.Empty;
        public string RequiredPermission { get; set; } = string.Empty;
        public string ViewMode { get; set; } = string.Empty;
        public string CategoryType { get; set; } = string.Empty;
        public string SearchAllowance { get; set; } = string.Empty;
        public int OrderId { get; set; }
    }
}
