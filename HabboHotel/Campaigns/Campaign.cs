using Plus.Plugin;

namespace Plus.HabboHotel.Campaigns;

public readonly record struct CampaignId(int Value);

public readonly record struct CampaignCode
{
    public const int MaxLength = 64;

    private CampaignCode(string value) => Value = value;

    public string Value { get; }

    public static bool TryParse(string? text, out CampaignCode code)
    {
        code = default;

        if (string.IsNullOrEmpty(text) || text.Length > MaxLength || !text.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '_')) {
            return false;
        }

        code = new CampaignCode(text);

        return true;
    }

    public override string ToString() => Value;
}

[Flags]
public enum CampaignContent
{
    None = 0,
    Quests = 1,
    RewardTrack = 2,
    Calendar = 4,
    Plugin = 8,
}

public sealed record CampaignPromo(string Title, string Image, string Link)
{
    public static readonly CampaignPromo None = new("", "", "");
}

public sealed record Campaign(
    CampaignId Id,
    CampaignCode Code,
    string Name,
    string Owner,
    CampaignWindow Window,
    CampaignPromo Promo,
    CampaignContent Contents,
    int Revision,
    int? UpdatedBy,
    DateTimeOffset UpdatedAt)
{
    public const string HotelOwner = "hotel";

    public static string PluginOwner(string pluginId) => "plugin:" + pluginId;
}
