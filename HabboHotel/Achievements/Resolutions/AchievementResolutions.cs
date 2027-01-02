using Microsoft.Extensions.Logging;
using Plus.Communication.Packets.Outgoing.Resolutions;
using Plus.Core;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.DataFormat;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Users;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Achievements.Resolutions;

[Singleton]
public interface IAchievementResolutions
{
    /// <summary>Sends the choices or the progress of a furni of the player. With an achievement id the player takes that challenge.</summary>
    void Open(GameClient session, uint itemId, int achievementId);

    void Reset(GameClient session, uint itemId);
}

public sealed class AchievementResolutions(IResolutionStore store, IAchievementManager achievements, IRoomManager rooms, TimeProvider clock,
    ILogger<AchievementResolutions> logger) : IAchievementResolutions, IStartable
{
    public int StartOrder => 30;

    public Task Start()
    {
        achievements.LevelReached += Complete;

        return Task.CompletedTask;
    }

    public void Open(GameClient session, uint itemId, int achievementId)
    {
        if (FindOwnItem(session, itemId) is not { } item) {
            return;
        }

        var habbo = session.GetHabbo();
        var resolution = store.Find(itemId);

        // A furni that changed hands starts again for its new owner.
        if (resolution != null && resolution.UserId != habbo.Id) {
            store.End(itemId, Publish(item, AchievementResolutionDataFormat.Write(ResolutionFurniState.NotStarted)));
            resolution = null;
        }

        if (resolution != null) {
            ShowProgress(session, item, resolution);
        }
        else if (StateOf(item) is ResolutionFurniState.NotStarted or ResolutionFurniState.InProgress && store.FindFurni(item.Definition.ItemName) is { } furni) {
            var choices = ChoicesOf(habbo, furni);

            if (achievementId > 0) {
                Choose(session, item, furni, choices.FirstOrDefault(choice => choice.AchievementId == achievementId));
            }
            else {
                session.Send(new AchievementResolutionsComposer(itemId, choices, furni.Days * 86_400));
            }
        }
    }

    public void Reset(GameClient session, uint itemId)
    {
        if (FindOwnItem(session, itemId) is { } item && store.Find(itemId) is { } resolution && resolution.EndsAt > clock.GetUtcNow()) {
            store.End(itemId, Publish(item, AchievementResolutionDataFormat.Write(ResolutionFurniState.NotStarted)));
        }
    }

    private void Choose(GameClient session, Item item, ResolutionFurni furni, ResolutionChoice? choice)
    {
        var habbo = session.GetHabbo();

        if (choice is not { State: ResolutionChoiceState.Open } || achievements.Achievements.Values.FirstOrDefault(known => known.Id == choice.AchievementId) is not { GroupName: { } group } achievement) {
            return;
        }

        var resolution = new Resolution(item.Id, habbo.Id, group, choice.TargetLevel, clock.GetUtcNow().AddDays(furni.Days));
        var data = AchievementResolutionDataFormat.Write(ResolutionFurniState.InProgress, achievement.BadgeCode(choice.TargetLevel), habbo.Username, Today());

        if (store.Start(resolution, data, clock.GetUtcNow())) {
            Publish(item, data);
            ShowProgress(session, item, resolution);
        }
    }

    private void ShowProgress(GameClient session, Item item, Resolution resolution)
    {
        var left = resolution.EndsAt - clock.GetUtcNow();

        if (left <= TimeSpan.Zero) {
            store.End(item.Id, Publish(item, AchievementResolutionDataFormat.Write(ResolutionFurniState.Failed)));

            return;
        }

        if (!achievements.Achievements.TryGetValue(resolution.Group, out var achievement) || !achievement.Levels.TryGetValue(resolution.TargetLevel, out var target)) {
            return;
        }

        var score = session.GetHabbo().GetAchievementData(resolution.Group)?.Progress ?? 0;
        session.Send(new AchievementResolutionProgressComposer(new(item.Id, achievement.Id, achievement.BadgeCode(target.Level), Math.Min(score, target.Requirement),
            target.Requirement, (int)Math.Min(left.TotalSeconds, int.MaxValue))));
    }

    private List<ResolutionChoice> ChoicesOf(Habbo habbo, ResolutionFurni furni)
    {
        var inProgress = store.GroupsInProgress(habbo.Id, clock.GetUtcNow());
        var choices = new List<ResolutionChoice>();

        foreach (var group in furni.Achievements) {
            if (!achievements.Achievements.TryGetValue(group, out var achievement) || achievement.HighestLevel == 0) {
                continue;
            }

            var level = habbo.GetAchievementData(group)?.Level ?? 0;
            var target = furni.Target(achievement, level);
            choices.Add(new(achievement.Id, level, achievement.BadgeCode(target?.Level ?? achievement.HighestLevel), target?.Level ?? achievement.HighestLevel,
                target == null ? ResolutionChoiceState.AllLevelsDone : inProgress.Contains(group) ? ResolutionChoiceState.AlreadyChosen : ResolutionChoiceState.Open));
        }

        return choices;
    }

    private void Complete(GameClient session, string group, int level)
    {
        var habbo = session.GetHabbo();

        try {
            foreach (var reached in store.FindReached(habbo.Id, group, level, clock.GetUtcNow())) {
                var badge = achievements.Achievements[group].BadgeCode(reached.TargetLevel);
                var data = AchievementResolutionDataFormat.Write(ResolutionFurniState.Achieved, badge, habbo.Username, Today());
                store.End(reached.ItemId, data);

                if (rooms.TryGetRoom(reached.RoomId, out var room) && room.GetRoomItemHandler().GetItem(reached.ItemId) is { } item) {
                    Publish(item, data);
                    session.Send(new AchievementResolutionCompletedComposer(item.Definition.ItemName, badge));
                }
                else if (habbo.Inventory?.Furniture.GetItem(reached.ItemId) is { } owned) {
                    owned.ExtraData.Store(data);
                    session.Send(new AchievementResolutionCompletedComposer(owned.Definition.ItemName, badge));
                }
                else {
                    session.Send(new AchievementResolutionCompletedComposer("", badge));
                }
            }
        }
        catch (Exception exception) {
            logger.LogError(exception, "Completing the achievement challenge {Group} of user {UserId} failed", group, habbo.Id);
        }
    }

    private static Item? FindOwnItem(GameClient session, uint itemId)
    {
        var habbo = session.GetHabbo();
        var item = habbo.CurrentRoom?.GetRoomItemHandler().GetItem(itemId);

        return item is { IsTemporary: false, Definition.InteractionType: InteractionType.AchievementResolution } && item.OwnerId == habbo.Id ? item : null;
    }

    private static ResolutionFurniState StateOf(Item item) =>
        item.ExtraData is AchievementResolutionDataFormat { Data: [var state, ..] } && Enum.TryParse<ResolutionFurniState>(state, out var parsed) ? parsed : ResolutionFurniState.NotStarted;

    private static string Publish(Item item, string data)
    {
        item.ExtraData.Store(data);
        item.UpdateState(false, true);

        return data;
    }

    private string Today()
    {
        var now = clock.GetLocalNow();

        return $"{now.Day}-{now.Month}-{now.Year}";
    }
}
