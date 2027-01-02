using Plus.Communication.Packets;
using Plus.Communication.Packets.Outgoing.Rooms.Avatar;
using Plus.Communication.Packets.Outgoing.Rooms.Engine;
using Plus.Core;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items;

namespace Plus.HabboHotel.Rooms;

public partial class Room
{
    private const int NoAvatar = -1;

    private IReadOnlyList<GameClient> Spectators => Queue?.Spectators ?? [];

    /// <summary>The clients that show this room: of the users in it, and of the spectators.</summary>
    internal IEnumerable<GameClient> Viewers => _roomUserManager.GetRoomUsers().Select(user => user?.GetClient()).OfType<GameClient>().Concat(Spectators);

    internal bool IsWatchedBy(GameClient client) => Spectators.Contains(client);

    public void SendObjects(GameClient session)
    {
        GetGameMap().SendPlacementHeightMap(session);
        var presentation = GetGameMap().StaticModel.Presentation;
        session.Send(new FloorHeightMapComposer(GetGameMap().Model.GetRelativeHeightmap(), GetGameMap().StaticModel.WallHeight,
            presentation.HalfScale, Plus.HabboHotel.Items.AreaHide.AreaHideState.EntryHides(this), cameraX: presentation.CameraX, cameraY: presentation.CameraY, cameraZ: presentation.CameraZ));
        session.Send(new RoomVisualizationSettingsComposer(WallThickness, FloorThickness, Convert.ToBoolean(Hidewall)));
        var snapshotUsers = _roomUserManager.GetUserList().Where(user => user != null).ToArray();
        // The entrant gets the users already in the room as one Users packet (empty when nobody is there) before the furni, and its own Users entry after the wall items.
        // It gets no status update for itself here; that follows in the next room cycle.
        var entrant = snapshotUsers.FirstOrDefault(user => !user.IsBot && ReferenceEquals(user.GetClient(), session));
        var present = snapshotUsers.Where(user => !ReferenceEquals(user, entrant)).ToArray();
        session.Send(new UsersComposer(_userSnapshots.Capture(present)));
        // The transparency and highlight state comes right after that Users packet, before the floor items.
        GetWired()?.SendVisualizationState(session);

        foreach (var user in present) {
            SendUserExtras(session, user, entrant, includeEffect: user.EffectFurniStay == null);
        }

        // Users with a pending update get their status from the next room tick, which reaches this session too.
        var settledUsers = present.Where(user => !user.UpdateNeeded).ToArray();

        if (settledUsers.Length > 0) {
            session.Send(new UserUpdateComposer(RoomUserStatusSnapshot.Capture(settledUsers)));
        }

        // The effect of a user on an effect furni follows that user's first status, just like Habbo.
        foreach (var user in present.Where(user => user.EffectFurniStay != null && user.ShownEffect > 0)) {
            if (settledUsers.Contains(user)) {
                session.Send(new AvatarEffectComposer(user.VirtualId, user.ShownEffect));
            }
            else {
                user.EffectViewers.Enqueue(session);
            }
        }

        FurniVisibility.Seed(this);
        var snapshotFurniture = VisibleFloorItems.ToArray();
        var furnitureSnapshot = RoomFurnitureSnapshot.Capture(snapshotFurniture, OwnerId, OwnerName);
        session.Send(new ObjectsComposer(furnitureSnapshot));
        session.Send(new FurnitureMetadataComposer(furnitureSnapshot.Items));
        var snapshotWalls = VisibleWallItems.ToArray();
        var wallSnapshot = RoomFurnitureSnapshot.Capture(snapshotWalls, OwnerId, OwnerName);
        session.Send(new ItemsComposer(wallSnapshot));
        session.Send(new FurnitureMetadataComposer(wallSnapshot.Items));

        if (entrant != null && _userSnapshots.Capture(entrant) is { } entrantSnapshot) {
            session.Send(new UsersComposer(entrantSnapshot));
            SendUserExtras(session, entrant, entrant, includeEffect: false);
            // A cycle that ran during admission sent the status before the client knew the avatar.
            entrant.UpdateNeeded = true;
        }

        _wiredComponent?.SnapshotEnqueued(session, snapshotFurniture.Concat(snapshotWalls), snapshotUsers);
    }

    private void SendUserExtras(GameClient session, RoomUser user, RoomUser? entrant, bool includeEffect)
    {
        if (user.IsBot && user.BotData.DanceId > 0) {
            session.Send(new DanceComposer(user.VirtualId, user.BotData.DanceId));
        }
        else if (!user.IsBot && !user.IsPet && user.IsDancing) {
            session.Send(new DanceComposer(user.VirtualId, user.DanceId));
        }

        if (user.IsAsleep) {
            session.Send(new SleepComposer(user.VirtualId, true));
        }

        if (user.Hand.Snapshot is { Active: true } hand) {
            HandItemDelivery.SendEntry(this, user, hand, entrant, session);
        }

        if (includeEffect && (!user.IsBot && user.ShownEffect > 0 || user.WiredEffect > 0)) {
            session.Send(new AvatarEffectComposer(user.VirtualId, user.ShownEffect));
        }
    }

    public void AddTent(uint tentId)
    {
        if (_tents.ContainsKey(tentId)) {
            _tents.Remove(tentId);
        }

        _tents.Add(tentId, new());
    }

    public void RemoveTent(uint tentId)
    {
        if (!_tents.ContainsKey(tentId)) {
            return;
        }

        var users = _tents[tentId];

        foreach (var user in users.ToList()) {
            if (user?.GetClient()?.GetHabbo() is not { } member) {
                continue;
            }

            member.TentId = 0;
        }

        if (_tents.ContainsKey(tentId)) {
            _tents.Remove(tentId);
        }
    }

    public void AddUserToTent(uint tentId, RoomUser user)
    {
        if (user != null && user.GetClient()?.GetHabbo() is { } member) {
            if (!_tents.ContainsKey(tentId)) {
                _tents.Add(tentId, new());
            }

            if (!_tents[tentId].Contains(user)) {
                _tents[tentId].Add(user);
            }

            member.TentId = tentId;
        }
    }

    public void RemoveUserFromTent(uint tentId, RoomUser user)
    {
        if (user != null && user.GetClient()?.GetHabbo() is { } member) {
            if (!_tents.ContainsKey(tentId)) {
                _tents.Add(tentId, new());
            }

            if (_tents[tentId].Contains(user)) {
                _tents[tentId].Remove(user);
            }

            member.TentId = 0;
        }
    }

    /// <param name="heardBy">Gets the id of each player the packet went to.</param>
    public void SendToTent(int id, uint tentId, Func<RoomUser, IServerPacket> chat, Items.Wired.Speech.WiredSpeechAudience? audience = null, List<int>? heardBy = null)
    {
        if (!_tents.ContainsKey(tentId)) {
            return;
        }

        foreach (var user in _tents[tentId].ToList()) {
            if (user == null || user.GetClient() is not { } client || client.GetHabbo() is not { } member || member.IgnoresComponent?.IsIgnored(id) == true ||
                member.TentId != tentId || audience?.Hears(user) == false) {
                continue;
            }

            client.Send(chat(user));
            heardBy?.Add(user.HabboId);
        }
    }

    public void SendPacket(IServerPacket packet, bool withRightsOnly = false) => SendPacket(packet, withRightsOnly, null);

    /// <summary>
    /// Sends a chat packet to everyone in the room. Each copy carries the viewer's own room index as its receiver, so <paramref name="chat"/> composes it per viewer.
    /// A spectator has no room index; <paramref name="reaches"/> chooses among them as <paramref name="receives"/> does among the users.
    /// </summary>
    public void SendChat(Func<int, IServerPacket> chat, Func<RoomUser, bool>? receives = null, Func<GameClient, bool>? reaches = null)
    {
        if (_roomUserManager == null) {
            return;
        }

        foreach (var user in _roomUserManager.GetRoomUsers()) {
            if (user?.GetClient() is not { Revision: not null } client || receives?.Invoke(user) == false) {
                continue;
            }

            client.Send(chat(user.VirtualId));
        }

        SendSpectatorChat((_, avatar) => chat(avatar), reaches);
    }

    internal void SendSpectatorChat(Func<GameClient, int, IServerPacket> chat, Func<GameClient, bool>? reaches = null)
    {
        foreach (var client in Spectators) {
            if (reaches?.Invoke(client) != false) {
                client.Send(chat(client, NoAvatar));
            }
        }
    }

    public void SetWiredHidden(bool hidden)
    {
        HideWired = hidden;
        var wired = GetRoomItemHandler().GetFloor.Where(item => item.IsWired).ToArray();

        if (hidden) {
            foreach (var item in wired) {
                SendPacket(new ObjectRemoveComposer(item.Id, item.IsTemporary, item.UserId));
            }

            return;
        }

        // A box inside a hidden area is not on the clients and stays off them.
        wired = wired.Where(item => !FurniVisibility.IsConcealed(this, item)).ToArray();

        var wiredSnapshot = RoomFurnitureSnapshot.Capture(wired, OwnerId, OwnerName);

        SendPacket(new ObjectsComposer(wiredSnapshot), false, viewer =>
        {
            foreach (var item in wired) {
                _wiredComponent?.ObjectEnqueued(viewer, item, null);
            }
        });
        SendPacket(new FurnitureMetadataComposer(wiredSnapshot.Items));
    }

    public void SendObject(Item item)
    {
        if (FurniVisibility.ConcealOnArrival(this, item)) {
            return;
        }

        if (item is { IsTemporary: true, IsFloorItem: true }) {
            SendTemporaryFloorItems([item]);

            return;
        }

        var furniture = RoomItemSnapshot.Capture(item);

        SendPacket(item.IsWallItem ? new ItemAddComposer(furniture) : new ObjectAddComposer(furniture), false,
            viewer => _wiredComponent?.ObjectEnqueued(viewer, item, null));
        SendPacket(new FurnitureMetadataComposer([furniture]));
    }

    internal void SendTemporaryFloorItems(IReadOnlyList<Item> items)
    {
        if (items.Count == 0) {
            return;
        }

        // Two templates arrive together in one Objects message.
        var snapshot = RoomFurnitureSnapshot.Capture(items, OwnerId, OwnerName);
        SendPacket(new ObjectsComposer(snapshot), false, viewer =>
        {
            foreach (var item in items) {
                _wiredComponent?.ObjectEnqueued(viewer, item, null);
            }
        });
        SendPacket(new FurnitureMetadataComposer(snapshot.Items));
    }

    internal void SendTemporaryWallItems(IReadOnlyList<Item> items)
    {
        if (items.Count == 0) {
            return;
        }

        var snapshot = RoomFurnitureSnapshot.Capture(items, OwnerId, OwnerName);
        SendPacket(new ItemsComposer(snapshot), false, viewer =>
        {
            foreach (var item in items) {
                _wiredComponent?.ObjectEnqueued(viewer, item, null);
            }
        });
        SendPacket(new FurnitureMetadataComposer(snapshot.Items));
    }

    public void SendUser(RoomUser user)
    {
        var snapshot = _userSnapshots.Capture(user);

        if (snapshot != null) {
            SendPacket(new UsersComposer(snapshot), false, viewer => _wiredComponent?.ObjectEnqueued(viewer, null, user));
        }
    }

    internal void SendPacketToOthers(IServerPacket packet, GameClient except) => SendPacket(packet, false, null, except);

    // The admitted user's own client gets its Users entry with the room snapshot instead (SendObjects).
    public void SendUserToOthers(RoomUser user)
    {
        var snapshot = _userSnapshots.Capture(user);

        if (snapshot != null) {
            SendPacket(new UsersComposer(snapshot), false, viewer => _wiredComponent?.ObjectEnqueued(viewer, null, user), user.GetClient());
        }
    }

    internal void SendHandItem(RoomUser actor, HandItem hand)
    {
        try {
            if (_roomUserManager is { } users) {
                HandItemDelivery.Broadcast(this, actor, hand, users.GetRoomUsers(), Spectators);
            }
        }
        catch (Exception e) {
            ExceptionLogger.LogException(e);
        }
    }

    private void SendPacket(IServerPacket packet, bool withRightsOnly, Action<RoomUser>? enqueued, GameClient? except = null)
    {
        if (packet == null) {
            return;
        }

        try {
            if (_roomUserManager == null) {
                return;
            }

            GameClient.SendBroadcast(packet, GetRecipients());

            IEnumerable<GameClient> GetRecipients()
            {
                foreach (var user in _roomUserManager.GetRoomUsers()) {
                    if (user == null || user.GetClient() is not { } client || ReferenceEquals(client, except) || withRightsOnly && !CheckRights(client)) {
                        continue;
                    }

                    yield return client;
                    // SendBroadcast sends inside its loop, so this runs after the packet is queued for this viewer.
                    enqueued?.Invoke(user);
                }

                foreach (var client in withRightsOnly ? [] : Spectators) {
                    yield return client;
                }
            }
        }
        catch (Exception e) {
            ExceptionLogger.LogException(e);
        }
    }

    // Clients whose revision does not map the data composer get the full update instead; the mapping is checked before anything is sent to a client.
    internal void SendObjectData(Item item, string data, bool batch) => SendObjectData(item, StateData(item, data), batch);

    // Group furni send their whole group data with every state.
    private FurnitureDataSnapshot StateData(Item item, string state) =>
        (GuildFurnitureAppearance.IsGuildFurni(item.Definition) ? FindGuildAppearance(item.GroupId)?.Data(state) : null)
        ?? FurnitureWireData.ForState(item.ExtraData, state);

    internal void SendObjectData(Item item, FurnitureDataSnapshot wire, bool batch)
    {
        IServerPacket packet = batch ? new ObjectsDataUpdateComposer([(item.Id, wire)]) : new ObjectDataUpdateComposer(item.Id, wire);

        try {
            if (_roomUserManager == null) {
                return;
            }

            var clients = Viewers.ToArray();
            bool Maps(GameClient client, uint id) => client.Revision?.InternalIdToOutgoingIdMapping.ContainsKey(id) == true;
            GameClient.SendBroadcast(packet, clients.Where(client => Maps(client, packet.MessageId)));
            var fallback = clients.Where(client => !Maps(client, packet.MessageId) && Maps(client, Plus.Communication.Packets.Outgoing.ServerPacketHeader.ObjectUpdateComposer)).ToArray();

            if (fallback.Length > 0) {
                var legacy = RoomItemSnapshot.Capture(item) with { Data = wire };
                GameClient.SendBroadcast(new ObjectUpdateComposer(legacy), fallback);
                GameClient.SendBroadcast(new FurnitureMetadataComposer([legacy]), fallback);
            }
        }
        catch (Exception e) {
            ExceptionLogger.LogException(e);
        }
    }

    /// <summary>
    /// Several floor items' data in one ObjectsDataUpdate; clients whose revision does not map it get each item's full
    /// update instead.
    /// </summary>
    /// <summary>
    /// The tick's box flashes go out before its Wired movement packet: the ObjectsDataUpdate with the fired boxes precedes the WiredMovements of the same firing.
    /// </summary>
    internal void FlushWiredFlashes() => _wiredComponent?.FlushFlashes();
    internal void FlushWiredFlashData() => _wiredComponent?.FlushFlashData();

    /// <summary>Sends a Wired movement packet after the pending box flashes and furni states (see WiredComponent.SendWiredMovement).</summary>
    internal void SendWiredMovement(IServerPacket packet)
    {
        if (_wiredComponent is { } wired) {
            wired.SendWiredMovement(packet);
        }
        else {
            SendPacket(packet);
        }
    }

    /// <param name="visits">Items a user sees only when its <see cref="RoomUser.Visit"/> is at most this (<see cref="RoomUserManager.Visits"/>).</param>
    internal void SendObjectsData(IReadOnlyList<Item> items, IReadOnlyDictionary<Item, int>? visits = null)
    {
        if (_roomUserManager == null) {
            return;
        }

        var users = _roomUserManager.GetRoomUsers().Where(user => user?.GetClient() != null);

        // Users who are past the same number of visit limits see the same items.
        foreach (var audience in users.GroupBy(user => visits?.Values.Count(limit => user.Visit > limit) ?? 0)) {
            var user = audience.First();
            SendObjectsData([.. items.Where(item => visits?.TryGetValue(item, out var limit) != true || user.Visit <= limit)],
                [.. audience.Select(member => member.GetClient()!)]);
        }

        SendObjectsData(items, [.. Spectators]);
    }

    private void SendObjectsData(IReadOnlyList<Item> items, GameClient[] clients)
    {
        if (items.Count == 0 || clients.Length == 0) {
            return;
        }

        IServerPacket packet = new ObjectsDataUpdateComposer([.. items.Select(item => (item.Id, StateData(item, item.LegacyDataString)))]);

        try {
            bool Maps(GameClient client, uint id) => client.Revision?.InternalIdToOutgoingIdMapping.ContainsKey(id) == true;
            GameClient.SendBroadcast(packet, clients.Where(client => Maps(client, packet.MessageId)));
            var fallback = clients.Where(client => !Maps(client, packet.MessageId) && Maps(client, Plus.Communication.Packets.Outgoing.ServerPacketHeader.ObjectUpdateComposer)).ToArray();

            if (fallback.Length > 0) {
                foreach (var item in items) {
                    var legacyFurniture = RoomItemSnapshot.Capture(item);
                    GameClient.SendBroadcast(new ObjectUpdateComposer(legacyFurniture), fallback);
                    GameClient.SendBroadcast(new FurnitureMetadataComposer([legacyFurniture]), fallback);
                }
            }
        }
        catch (Exception e) {
            ExceptionLogger.LogException(e);
        }
    }

    public void SendPacket(List<IServerPacket> packets)
    {
        if (packets.Count <= 1) {
            foreach (var packet in packets) {
                SendPacket(packet);
            }

            return;
        }

        try {
            if (_roomUserManager == null) {
                return;
            }

            GameClient.SendBroadcast(packets, Viewers.ToList());
        }
        catch (Exception e) {
            ExceptionLogger.LogException(e);
        }
    }
}
