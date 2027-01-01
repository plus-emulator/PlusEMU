using System.Data;
using Dapper;

namespace Plus.HabboHotel.Rooms.Chat.Commands;

internal enum RoomCommandSetting
{
    Push,
    SuperPush,
    Pull,
    SuperPull,
    Enables,
    RespectNotifications,
    PetMorphs
}

internal static class RoomCommandStore
{
    internal static void SetOption(IDbConnection connection, uint roomId, RoomCommandSetting setting, bool value)
    {
        var column = setting switch
        {
            RoomCommandSetting.Push => "push_enabled",
            RoomCommandSetting.SuperPush => "spush_enabled",
            RoomCommandSetting.Pull => "pull_enabled",
            RoomCommandSetting.SuperPull => "spull_enabled",
            RoomCommandSetting.Enables => "enables_enabled",
            RoomCommandSetting.RespectNotifications => "respect_notifications_enabled",
            RoomCommandSetting.PetMorphs => "pet_morphs_allowed",
            _ => throw new ArgumentOutOfRangeException(nameof(setting))
        };

        connection.Execute($"UPDATE rooms SET `{column}`=@value WHERE id=@roomId LIMIT 1", new { value, roomId });
    }

    internal static void SetDiagonalSqueeze(IDbConnection connection, bool squeeze, uint roomId) =>
        connection.Execute("UPDATE rooms SET diagonal_squeeze=@squeeze WHERE id=@roomId LIMIT 1", new { squeeze, roomId });

    internal static void SetWiredHidden(IDbConnection connection, bool hidden, uint roomId) =>
        connection.Execute("UPDATE rooms SET hide_wired=@hidden WHERE id=@roomId LIMIT 1", new { hidden, roomId });

    internal static void SetSalePrice(IDbConnection connection, uint roomId, int price) =>
        connection.Execute("UPDATE rooms SET sale_price=@price WHERE id=@roomId LIMIT 1", new { price, roomId });

    internal static void SetVisitorLimit(IDbConnection connection, uint roomId, int maxAmount) =>
        connection.Execute("UPDATE rooms SET users_max=@maxAmount WHERE id=@roomId LIMIT 1", new { maxAmount, roomId });
}
