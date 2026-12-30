using System.Data;
using Dapper;

namespace Plus.HabboHotel.Rooms.Chat.Commands;

internal static class UserCommandStore
{
    internal static bool SetForcedEffectsDisabled(IDbConnection connection, int userId, bool value) =>
        connection.Execute("UPDATE users_settings SET disable_forced_effects = @value WHERE user_id = @userId LIMIT 1",
            new { value, userId }) == 1;

    internal static bool SetMimicAllowed(IDbConnection connection, int userId, bool value) =>
        connection.Execute("UPDATE users_settings SET allow_mimic = @value WHERE user_id = @userId LIMIT 1",
            new { value, userId }) == 1;

    internal static void SetGiftsAllowed(IDbConnection connection, int userId, bool allowGifts) =>
        connection.Execute("UPDATE users_settings SET allow_gifts=@allowGifts WHERE user_id=@userId",
            new { allowGifts, userId });

    internal static void SetBotsMuted(IDbConnection connection, int userId, bool muted) =>
        connection.Execute("UPDATE users_settings SET bots_muted=@muted WHERE user_id=@userId LIMIT 1",
            new { muted, userId });

    internal static void SetPetsMuted(IDbConnection connection, int userId, bool muted) =>
        connection.Execute("UPDATE users_settings SET pets_muted=@muted WHERE user_id=@userId LIMIT 1",
            new { muted, userId });

    internal static void SaveLook(IDbConnection connection, string look, int userId) =>
        connection.Execute("UPDATE users SET look=@look WHERE id=@userId LIMIT 1", new { look, userId });

    internal static void SaveGenderAndLook(IDbConnection connection, string gender, string look, int userId) =>
        connection.Execute("UPDATE users SET gender=@gender,look=@look WHERE id=@id LIMIT 1",
            new { Gender = gender, Look = look, Id = userId });
}
