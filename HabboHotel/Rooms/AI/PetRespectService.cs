using Plus.Communication.Packets.Outgoing.Pets;
using Plus.Core.Settings;
using Plus.HabboHotel.Achievements;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Quests;
using Plus.HabboHotel.Rooms.AI.MonsterPlants;
using Plus.HabboHotel.Users;

namespace Plus.HabboHotel.Rooms.AI;

public interface IPetRespectService
{
    void Respect(Room room, GameClient session, int petId);
}

public sealed class PetRespectService(IAchievementManager achievements, IQuestManager quests,
    IRewardTrackManager rewards, IMonsterPlantStore? plants = null, TimeProvider? clock = null, ISettingsManager? settings = null) : IPetRespectService
{
    public void Respect(Room room, GameClient session, int petId)
    {
        var habbo = session.GetHabbo();
        var stats = habbo.HabboStats;

        if (ReferenceEquals(habbo.CurrentRoom, room) && room.GetRoomUserManager().TryGetPet(petId, out var plantUser)
            && plantUser.PetData is { Plant: not null } plantPet && plantUser.RoomId == room.Id) {
            lock (room.MonsterPlantSync) {
                Treat(room, session, plantUser, plantPet, plantPet.Plant!);
            }

            return;
        }

        if (!ReferenceEquals(habbo.CurrentRoom, room) || stats == null || stats.DailyPetRespectPoints <= 0) {
            return;
        }

        var users = room.GetRoomUserManager();
        var actor = users.GetRoomUserByHabbo(habbo.Id);

        if (actor == null) {
            return;
        }

        if (!users.TryGetPet(petId, out var pet)) {
            var targetUser = users.GetRoomUserByHabbo(petId);
            var targetClient = targetUser?.GetClient();
            var target = targetClient?.GetHabbo();

            if (targetUser == null || target == null || target.HabboStats == null
                || !ReferenceEquals(target.CurrentRoom, room)) {
                return;
            }

            if (target.Id == habbo.Id) {
                session.SendWhisper("Oops, you cannot use this on yourself! (You haven't lost a point, simply reload!)");

                return;
            }

            quests.ProgressUserQuest(session, QuestType.SocialRespect);
            achievements.ProgressAchievement(session, "ACH_RespectGiven", 1);
            achievements.ProgressAchievement(targetClient!, "ACH_RespectEarned", 1);
            stats.DailyPetRespectPoints--;
            stats.RespectGiven++;
            target.HabboStats.Respect++;
            var scratch = actor.Hand.SetSilently(999999999, 5);

            if (room.RespectNotificationsEnabled) {
                room.SendPacket(new RespectPetNotificationComposer(targetUser.VirtualId, target.Id, target.Username, "FFFFFF"));
            }

            room.SendHandItem(actor, scratch);

            return;
        }

        if (pet?.PetData == null || pet.RoomId != room.Id) {
            return;
        }

        if (int.TryParse(settings?.GetOptionalValue("pets.respect.min_account_days"), out var requiredDays) && AccountDays(habbo) is var accountDays
            && accountDays < requiredDays) {
            session.Send(new PetRespectFailedComposer(requiredDays, accountDays));

            return;
        }

        stats.DailyPetRespectPoints--;
        achievements.ProgressAchievement(session, "ACH_PetRespectGiver", 1);
        var petScratch = actor.Hand.SetSilently(999999999, 5);
        pet.PetData.OnRespect();
        pet.Statusses["gst"] = "joy";
        pet.UpdateNeeded = true;
        PetVocals.Say(pet, PetVocal.Scratched);
        rewards.Progress(session, RewardTrackActions.PetRespect);
        room.SendHandItem(actor, petScratch);
    }

    private int AccountDays(Habbo habbo) =>
        habbo.AccountCreatedAt is { } createdAt ? (int)((clock ?? TimeProvider.System).GetUtcNow() - createdAt).TotalDays : int.MaxValue;

    /// <summary>Treating a plant uses no daily respect point: it refills a living plant's wellbeing and counts as respect.</summary>
    private void Treat(Room room, GameClient session, RoomUser user, Pet pet, MonsterPlant plant)
    {
        var now = (clock ?? TimeProvider.System).GetUtcNow();

        if (plants == null || plant.AfterTreat(now) is not { } treated) {
            return;
        }

        plants.Save(treated);
        pet.Plant = treated;
        pet.Respect++;
        pet.DbState = PetDatabaseUpdateState.NeedsUpdate;

        room.SendPacket(new PetTreatedComposer(pet.Respect, pet.OwnerId, pet.PetId, pet.Name, pet.Type,
            int.TryParse(pet.Race, out var race) ? race : 0, pet.Color, pet.CustomParts, treated.Level(now), treated.Rarity));
        achievements.ProgressAchievement(session, "ACH_MonsterPlantTreater", 1);
        rewards.Progress(session, RewardTrackActions.TreatMonsterPlant);
    }
}
