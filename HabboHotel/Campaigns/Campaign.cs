using Plus.Plugin;

namespace Plus.HabboHotel.Campaigns;

public readonly record struct CampaignId(int Value);

/// <summary>1 to 64 characters of a-z, 0-9 and _.</summary>
public readonly record struct CampaignCode
{
    private CampaignCode(string value) => Value = value;

    public string Value { get; }

    public static bool TryParse(string? text, out CampaignCode code) => throw new NotImplementedException();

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
