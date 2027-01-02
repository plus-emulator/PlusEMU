using Plus.HabboHotel.Achievements.Resolutions;

namespace Plus.HabboHotel.Items.DataFormat;

/// <summary>A furni with an achievement challenge: state, badge code, player name and date. It is stored as these values separated by tabs.</summary>
public sealed class AchievementResolutionDataFormat : StringArrayDataFormat
{
    // The client draws no badge for this code.
    private const string NoBadge = "ACH_0";

    public AchievementResolutionDataFormat() => Store("");

    public static string Write(ResolutionFurniState state, string badge = NoBadge, string username = "", string date = "") =>
        string.Join('\t', (int)state, badge, username, date);

    public override string Serialize() => string.Join('\t', Data);

    public override void Store(string data)
    {
        var values = data.Split('\t');
        Data.Clear();
        Data.AddRange((values.Length == 4 ? data : Write(ResolutionFurniState.NotStarted)).Split('\t'));
        RaiseDataUpdated();
    }
}
