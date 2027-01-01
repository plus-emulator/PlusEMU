using Plus.Communication.Packets.Outgoing.Quests;
using Plus.Core.Settings;
using Plus.HabboHotel.Campaigns;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Users;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Quests;

[Singleton]
public interface IDailyQuests
{
    /// <summary>Sends the daily quest the player is doing, or the one at this place of the easy or hard quests of today.</summary>
    void Show(GameClient session, bool isEasy, int index);

    void Activate(GameClient session, int questId);

    /// <summary>Cancels the active quest.</summary>
    void Cancel(GameClient session);
}

public sealed class DailyQuests(IDailyQuestStore store, IQuestManager quests, IQuestProgressService progress, ISettingsManager settings, TimeProvider clock) : IDailyQuests
{
    private const string ChoicesSetting = "quests.daily_choices";
    private const int StandardChoices = 3;

    private readonly RequestPace _pace = new(clock, TimeSpan.FromMilliseconds(200));

    public void Show(GameClient session, bool isEasy, int index)
    {
        if (!_pace.Refuse(session)) {
            Send(session, isEasy, index);
        }
    }

    public void Activate(GameClient session, int questId)
    {
        if (quests.GetQuest(questId) is not { } quest) {
            return;
        }

        if (!quest.IsDaily) {
            progress.Start(session, questId);

            return;
        }

        var habbo = session.GetHabbo();
        var choices = ChoicesOf(habbo);

        if (choices.Easy.Contains(quest) || choices.Hard.Contains(quest)) {
            if (store.Renew(habbo.Id, questId, Today())) {
                habbo.Quests.Remove(questId, out _);
            }

            progress.StartDaily(session, quest);
        }

        Send(session, choices.Easy.Contains(quest), 0);
    }

    public void Cancel(GameClient session)
    {
        if (session.GetHabbo().HabboStats is not { QuestId: > 0 } stats) {
            return;
        }

        var isDaily = quests.GetQuest(stats.QuestId)?.IsDaily == true;
        progress.Cancel(session, stats.QuestId);

        if (isDaily) {
            Send(session, true, 0);
        }
    }

    private void Send(GameClient session, bool isEasy, int index)
    {
        var habbo = session.GetHabbo();
        var (easy, hard) = ChoicesOf(habbo);
        var active = quests.GetQuest(habbo.HabboStats?.QuestId ?? 0) is { IsDaily: true } current ? current : null;
        var choices = isEasy && easy.Count > 0 || hard.Count == 0 ? easy : hard;

        if ((active ?? (choices.Count == 0 ? null : choices[(int)((uint)index % choices.Count)])) is not { } quest) {
            session.Send(new QuestDailyComposer(null, 0, 0));

            return;
        }

        var wire = quests.Wire(session, quest) with { IsEasy = easy.Contains(quest), UserProgress = quest == active ? habbo.GetQuestProgress(quest.Id) : 0 };
        session.Send(new QuestDailyComposer(wire, easy.Count, hard.Count));
    }

    /// <summary>The same quests for every player of the hotel, without the ones this player finished today.</summary>
    private (List<Quest> Easy, List<Quest> Hard) ChoicesOf(Habbo habbo)
    {
        var today = Today();
        var levels = store.Load();
        var started = store.StartedOn(habbo.Id, today);
        var amount = int.TryParse(settings.GetOptionalValue(ChoicesSetting), out var value) && value >= 0 ? value : StandardChoices;
        var offered = quests.GetQuests().Where(quest => quest.IsDaily && levels.ContainsKey(quest.Id) && quests.IsOpen(quest))
            .OrderBy(quest => Shuffle(today, quest.Id)).ToLookup(quest => levels[quest.Id]);

        return (Left(offered[true]), Left(offered[false]));

        List<Quest> Left(IEnumerable<Quest> choices) =>
            [.. choices.Take(amount).Where(quest => !(started.Contains(quest.Id) && quest.IsCompleted(habbo.GetQuestProgress(quest.Id))))];
    }

    // The order depends only on the day and the quest, so it is the same after a restart.
    private static uint Shuffle(DateOnly day, int questId)
    {
        var mixed = (uint)day.DayNumber * 2654435761 ^ (uint)questId * 2246822519;
        mixed = (mixed ^ mixed >> 15) * 3266489917;

        return mixed ^ mixed >> 13;
    }

    private DateOnly Today() => DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
}
