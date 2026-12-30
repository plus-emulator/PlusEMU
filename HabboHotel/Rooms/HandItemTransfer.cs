using Plus.Communication.Packets.Outgoing.Rooms.Avatar;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Quests;

namespace Plus.HabboHotel.Rooms;

internal static class HandItemTransfer
{
    internal static void Give(Room room, GameClient session, int targetId, bool toPet, IQuestManager quests)
    {
        var habbo = session.GetHabbo();

        if (habbo == null || !ReferenceEquals(habbo.CurrentRoom, room) || room.MDisposed
            || room.GetRoomUserManager() is not { } users || users.GetRoomUserByHabbo(habbo.Id) is not { } actor
            || !users.IsCurrentVisit(actor, session)) {
            return;
        }

        RoomUser? target;

        if (toPet) {
            users.TryGetPet(targetId, out target);
        }
        else {
            target = users.GetRoomUserByHabbo(targetId);
        }

        if (target == null || !target.IsAttachedTo(room)) {
            return;
        }

        var nearby = Math.Abs(actor.X - target.X) < 3 && Math.Abs(actor.Y - target.Y) < 3;

        if (!nearby && !habbo.Access.Can(PermissionKeys.ModerationTool)) {
            return;
        }

        if (toPet) {
            // A pet cannot hold the item.
            if (actor.Hand.BeginPass() is { } offered) {
                actor.Hand.EndPass(offered, delivered: true);
            }

            return;
        }

        var receiver = target.GetClient();

        if (!users.IsCurrentVisit(target, receiver) || actor.Hand.BeginPass() is not { } gift) {
            return;
        }

        var giverId = actor.VirtualId;
        var self = ReferenceEquals(actor, target);
        var delivered = false;
        var toClear = gift;

        try {
            if (gift.Id == 8) {
                quests.ProgressUserQuest(session, QuestType.GiveCoffee);
            }

            if (!users.IsCurrentVisit(actor, session) || !users.IsCurrentVisit(target, receiver) || !actor.Hand.IsCurrent(gift)) {
                return;
            }

            var received = target.Hand.Carry(gift.Id);
            delivered = received.Active;
            toClear = self ? received : gift;
        }
        finally {
            actor.Hand.EndPass(toClear, delivered);
        }

        if (!delivered || !users.IsCurrentVisit(target, receiver)) {
            return;
        }

        target.DanceId = 0;

        if (receiver != null) {
            GameClient.SendBroadcast(new HandItemReceivedComposer(giverId, self ? 0 : gift.Id), [receiver], client => users.IsCurrentVisit(target, client));
        }
    }
}
