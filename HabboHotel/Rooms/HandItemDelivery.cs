using Plus.Communication.Packets.Outgoing.Rooms.Avatar;
using Plus.HabboHotel.GameClients;

namespace Plus.HabboHotel.Rooms;

internal static class HandItemDelivery
{
    internal static void Send(Room room, RoomUser actor, HandItem hand, IEnumerable<(RoomUser? Visit, GameClient? Client)> viewers)
    {
        var users = room.GetRoomUserManager();
        RoomUser? visit = null;
        var sending = hand;
        var accepted = false;

        if (!actor.Hand.BeginDelivery(hand)) {
            return;
        }

        try {
            GameClient.SendBroadcast(new CarryObjectComposer(actor.VirtualId, hand.Id), Recipients(), CanSend);
        }
        finally {
            actor.Hand.EndDelivery();
        }

        bool Current(GameClient client) => !room.MDisposed && users?.IsCurrentActor(actor) == true
            && (visit == null ? ReferenceEquals(client.GetHabbo()?.CurrentRoom, room) : users.IsCurrentVisit(visit, client));

        bool CanSend(GameClient client)
        {
            accepted = Current(client) && actor.Hand.IsCurrent(sending);

            return accepted;
        }

        IEnumerable<GameClient> Recipients()
        {
            foreach (var (viewer, client) in viewers) {
                if (client == null) {
                    continue;
                }

                visit = viewer;
                sending = hand;
                accepted = false;
                yield return client;

                // SendBroadcast queues this viewer's packet before advancing. A replacement can overtake it inside the send callback.
                if (!accepted) {
                    continue;
                }

                var current = actor.Hand.Snapshot;

                if (current.Id == sending.Id || !Current(client)) {
                    continue;
                }

                sending = current;
                accepted = false;
                GameClient.SendBroadcast(new CarryObjectComposer(actor.VirtualId, sending.Id), [client], CanSend);

                if (accepted && Current(client)) {
                    actor.Hand.RefreshIfChanged(sending);
                }
            }
        }
    }
}
