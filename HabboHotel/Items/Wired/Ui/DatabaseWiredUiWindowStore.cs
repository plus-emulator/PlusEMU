using System.Text.Json;
using Dapper;
using Plus.Database;

namespace Plus.HabboHotel.Items.Wired.Ui;

/// <summary>The window of each UI furni as one row of <c>wired_item_configurations</c>, named by the furni's classname.</summary>
public sealed class DatabaseWiredUiWindowStore(IDatabase database) : IWiredUiWindowStore
{
    private const int SchemaVersion = 1;

    public WiredUiWindow? Load(uint itemId)
    {
        using var connection = database.Connection();
        var json = connection.QuerySingleOrDefault<string>("SELECT configuration FROM wired_item_configurations WHERE item_id=@itemId AND schema_version=@SchemaVersion",
            new { itemId, SchemaVersion });

        try {
            return json is null ? null : JsonSerializer.Deserialize<StoredWindow>(json)?.ToWindow(itemId);
        }
        catch (JsonException) {
            return null;
        }
    }

    public void Save(WiredUiWindow window, string classname)
    {
        using var connection = database.Connection();
        connection.Execute("INSERT INTO wired_item_configurations (item_id, box_name, schema_version, configuration) VALUES (@Id, @Name, @Version, @Json) "
            + "ON DUPLICATE KEY UPDATE box_name=@Name, schema_version=@Version, configuration=@Json",
            new { Id = window.FurniId, Name = classname, Version = SchemaVersion, Json = JsonSerializer.Serialize(StoredWindow.From(window)) });
    }

    private sealed record StoredWindow(WiredUiWindowType Type, string Group, string Title, string Body, string Primary, string? Secondary,
        int[] Keys, bool BindWasd, bool Repeat, string? CutsceneId = null, StoredOption[]? Options = null)
    {
        public static StoredWindow From(WiredUiWindow window) => window.Content switch
        {
            WiredUiNotification n => new(window.Type, window.Group, window.Title, n.Body, n.Primary, null, [], false, false),
            WiredUiWarning w => new(window.Type, window.Group, window.Title, w.Body, w.Primary, w.Secondary, [], false, false),
            WiredUiConfirmation c => new(window.Type, window.Group, window.Title, c.Body, c.Primary, c.Secondary, [], false, false),
            WiredUiKeyboard k => new(window.Type, window.Group, window.Title, "", "", null, [.. k.Keys], k.BindWasd, k.Repeat),
            WiredUiCutscene s => new(window.Type, window.Group, window.Title, "", "", null, [], false, false, s.Id,
                [.. s.Options.Select(option => new StoredOption(option.Id, option.Text))]),
            _ => throw new ArgumentException("Only the UI furni types are stored.", nameof(window))
        };

        public WiredUiWindow? ToWindow(uint itemId)
        {
            WiredUiContent? content = Type switch
            {
                WiredUiWindowType.Notification => new WiredUiNotification(Body, Primary),
                WiredUiWindowType.Warning => new WiredUiWarning(Body, Primary, Secondary),
                WiredUiWindowType.Confirmation => new WiredUiConfirmation(Body, Primary, Secondary ?? ""),
                WiredUiWindowType.Keyboard => new WiredUiKeyboard([.. Keys ?? []], BindWasd, Repeat),
                WiredUiWindowType.Cutscene => new WiredUiCutscene(CutsceneId ?? "", [.. (Options ?? []).Select(option => new WiredUiCutsceneOption(option.Id ?? "", option.Text ?? ""))]),
                _ => null
            };

            return content is null ? null : new(itemId, Group ?? "", Title ?? "", content);
        }
    }

    private sealed record StoredOption(string Id, string Text);
}
