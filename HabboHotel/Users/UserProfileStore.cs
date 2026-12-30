using System.Data;
using Dapper;
using Plus.Database;

namespace Plus.HabboHotel.Users;

internal readonly struct UserProfileStore(IDatabase database) : IDisposable
{
    private readonly IDbConnection _connection = database.Connection();

    public void SaveLook(int userId, string look, string gender) =>
        UpdateUser(userId,
            "UPDATE users SET look=@look, gender=@gender WHERE id=@userId LIMIT 1",
            new { look, gender, userId });

    public void SaveMotto(int userId, string motto) =>
        UpdateUser(userId,
            "UPDATE users SET motto=@motto WHERE id=@userId LIMIT 1",
            new { userId, motto });

    public void SetChatStylePreference(int userId, int bubbleId) =>
        UpdateUser(userId,
            "UPDATE users SET bubble_id=@bubbleId WHERE id=@userId LIMIT 1",
            new { bubbleId, userId });

    public Task SetChatPreference(int userId, bool enabled) =>
        UpdateSettingsAsync(userId,
            "UPDATE users_settings SET chat_preference = @enabled WHERE user_id = @userId LIMIT 1",
            new { enabled, userId });

    public Task SetMessengerInvitePreference(int userId, bool enabled) =>
        UpdateSettingsAsync(userId,
            "UPDATE users_settings SET ignore_invites = @enabled WHERE user_id = @userId LIMIT 1",
            new { enabled, userId });

    public Task SetSoundVolumes(int userId, int[] volumes) =>
        UpdateSettingsAsync(userId,
            "UPDATE users_settings SET volume = @volume WHERE user_id = @userId LIMIT 1",
            new { volume = string.Join(",", volumes), userId });

    public void SetChatDisplayPreferences(int userId, int chatMode, int bubbleWidth, int scrollSpeed) =>
        UpdateSettings(userId,
            "UPDATE users_settings SET chat_mode = @chatMode, chat_bubble_width = @bubbleWidth, " +
            "chat_scroll_speed = @scrollSpeed WHERE user_id = @userId LIMIT 1",
            new { chatMode, bubbleWidth, scrollSpeed, userId });

    public void SetChatSize(int userId, int chatSize) =>
        UpdateSettings(userId,
            "UPDATE users_settings SET chat_font_size = @chatSize WHERE user_id = @userId LIMIT 1",
            new { chatSize, userId });

    public void SetOnlineIndicatorPreference(int userId, int preference) =>
        UpdateSettings(userId,
            "UPDATE users_settings SET friend_online_indicator = @preference WHERE user_id = @userId LIMIT 1",
            new { preference, userId });

    public void SetKeyboardLayout(int userId, int layout) =>
        UpdateSettings(userId,
            "UPDATE users_settings SET keyboard_layout = @layout WHERE user_id = @userId LIMIT 1",
            new { layout, userId });

    public void SetWiredPreferences(int userId, WiredAccountPreferences preferences) =>
        UpdateSettings(userId,
            "UPDATE users_settings SET wired_menu_button = @MenuButton, wired_inspect_button = @InspectButton, wired_play_test = @PlayTestMode, " +
            "wired_whisper_disabled = @WhisperDisabled, wired_show_all_notifications = @ShowAllNotifications, wired_ui_style = @UiStyle " +
            "WHERE user_id = @userId LIMIT 1",
            new { preferences.MenuButton, preferences.InspectButton, preferences.PlayTestMode, preferences.WhisperDisabled, preferences.ShowAllNotifications, preferences.UiStyle, userId });

    public void SetFocusPreference(int userId, bool enabled)
    {
        // A missing settings row does not block a live focus change.
        _connection.Execute("UPDATE users_settings SET focus_preference=@enabled WHERE user_id=@userId LIMIT 1",
            new { enabled, userId });
    }

    private void UpdateUser(int userId, string sql, object values)
    {
        var updated = _connection.Execute(sql, values);

        if (updated != 1) {
            throw new DBConcurrencyException($"User {userId} no longer exists.");
        }
    }

    private void UpdateSettings(int userId, string sql, object values)
    {
        RequireSettings(userId, _connection.Execute(sql, values));
    }

    private async Task UpdateSettingsAsync(int userId, string sql, object values)
    {
        RequireSettings(userId, await _connection.ExecuteAsync(sql, values));
    }

    private static void RequireSettings(int userId, int updated)
    {
        if (updated != 1) {
            throw new DBConcurrencyException($"Settings for user {userId} no longer exist.");
        }
    }

    public void Dispose() => _connection.Dispose();
}
