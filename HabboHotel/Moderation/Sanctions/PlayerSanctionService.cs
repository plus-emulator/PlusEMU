using System.Collections.Immutable;
using System.Globalization;
using Plus.Communication.Packets.Outgoing.Help;
using Plus.Communication.Packets.Outgoing.Moderation;
using Plus.Core.Language;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Permissions;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Moderation.Sanctions;

[Singleton]
public interface IPlayerSanctionService
{
    /// <summary>Shows a player their own sanctions.</summary>
    void ShowOwn(GameClient session);

    /// <summary>Tells staff which measure the topic gives the player. A report stands for the player it is about.</summary>
    void Preview(GameClient staff, int reportId, int userId, int topicId);

    /// <summary>Gives the player the next measure. False when the staff member may not do that.</summary>
    Task<bool> GiveNext(GameClient staff, int userId, int topicId, string message);
}

public sealed class PlayerSanctionService(IPlayerSanctionRecord record, IModerationManager moderation, IModeratorActionService actions,
    IModerationSanctionService bans, ILanguageManager language, TimeProvider clock, IAccessControl? access = null) : IPlayerSanctionService
{
    private const int HoursInDay = 24;
    private const int SecondsInHour = 3600;

    // A second click on the button must not give the next measure as well.
    private static readonly TimeSpan RepeatPause = TimeSpan.FromSeconds(5);

    public void ShowOwn(GameClient session)
    {
        var userId = session.GetHabbo().Id;
        var now = clock.GetUtcNow();
        var sanctions = record.OnProbation(userId);
        session.Send(new SanctionStatusComposer([.. sanctions.Select((sanction, index) => new OwnSanction(sanction.Step, Describe(sanction), record.ProbationDays,
            (int)Math.Ceiling((sanction.ProbationEndsAt - now).TotalHours), index == 0 ? record.Next(userId, SanctionStep.Alert) : null))]));
    }

    public void Preview(GameClient staff, int reportId, int userId, int topicId)
    {
        if (moderation.TryGetTicket(reportId, out var ticket)) {
            userId = ticket.Reported?.Id ?? 0;
        }

        if (userId > 0 && Topic(topicId) is { } topic) {
            staff.Send(new CfhSanctionComposer(reportId, userId, record.Next(userId, StepOf(topic)), record.ProbationDays));
        }
    }

    public async Task<bool> GiveNext(GameClient staff, int userId, int topicId, string message)
    {
        if (Topic(topicId) is not { } topic || access?.Outranks(staff.GetHabbo().Id, userId) == false) {
            return false;
        }

        if (record.OnProbation(userId).FirstOrDefault() is { } last && last.AddedBy == staff.GetHabbo().Username && clock.GetUtcNow() - last.CreatedAt < RepeatPause) {
            return true;
        }

        var step = record.Next(userId, StepOf(topic));
        var right = step.Kind switch
        {
            SanctionKind.Alert => PermissionKeys.ModerationCaution,
            SanctionKind.Mute => PermissionKeys.ModerationMute,
            _ => PermissionKeys.ModerationBanSoft
        };

        if (!staff.GetHabbo().Access.Can(right)) {
            return false;
        }

        var text = message.Length > 0 ? message : topic.MessageText.Length > 0 ? topic.MessageText : language.TryGetValue("moderation.sanction.default_message");

        switch (step.Kind) {
            case SanctionKind.Alert:
                actions.Caution(staff, userId, text);
                break;
            case SanctionKind.Mute:
                actions.Mute(staff, userId, step.Hours * 60, text);
                break;
            default:
                await bans.Ban(staff, new(userId, text, step.Hours, false, false));
                break;
        }

        return true;
    }

    private ModerationPresetActions? Topic(int topicId) => moderation.UserActionPresets.Values.SelectMany(topics => topics).FirstOrDefault(topic => topic.Id == topicId);

    private static SanctionStep StepOf(ModerationPresetActions topic) => topic.DefaultSanction switch
    {
        "mute" => new(SanctionKind.Mute, Math.Max(topic.MuteTime, 1)),
        "ban" when topic.BanTime > 0 => SanctionStep.Ban(Math.Max(topic.BanTime / SecondsInHour, 1)),
        _ => SanctionStep.Alert
    };

    private string Describe(PlayerSanction sanction)
    {
        var hours = sanction.Step.Hours;
        var key = sanction.Step.Kind switch
        {
            SanctionKind.Alert => "alert",
            SanctionKind.Mute => "mute",
            SanctionKind.Ban => hours > HoursInDay ? "ban_days" : "ban",
            SanctionKind.BanPermanent => "ban_permanent",
            _ => "trade_lock"
        };
        var text = language.TryGetValue($"moderation.sanction.{key}")
            .Replace("%hours%", hours.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("%days%", ((hours + HoursInDay - 1) / HoursInDay).ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);

        return sanction.Reason.Length == 0 ? text
            : $"{text}\n{language.TryGetValue("moderation.sanction.reason").Replace("%reason%", sanction.Reason, StringComparison.Ordinal)}";
    }
}
