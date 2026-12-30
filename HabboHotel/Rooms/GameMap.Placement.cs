using Plus.Communication.Packets.Outgoing.Rooms.Engine;
using System.Drawing;
using Plus.Core;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items;

namespace Plus.HabboHotel.Rooms;

public partial class Gamemap
{
    internal PlacementTile ResolvePlacement(int x, int y, uint? excluding = null,
        Plus.HabboHotel.Items.Wired.Modern.WiredCollisionPolicy? collision = null)
    {
        var items = GetCoordinatedItems(new(x, y)).Where(item => item.Id != excluding && collision?.MovesWith(item) != true).ToArray();
        var helpers = items.Where(item => MagicTileHeight.IsMagicTile(item.Definition.InteractionType)).ToArray();

        if (helpers.Length > 0) {
            return new(helpers.Max(item => item.GetZ), true, true);
        }

        var height = Math.Max(Model.SqFloorHeight[x, y], items.Select(item => item.TotalHeight).DefaultIfEmpty(0).Max());
        var canStack = (Model.SqState[x, y] != SquareState.Blocked || IsWiredDoorLanding(new(x, y), collision))
            && !items.Any(item => !item.Definition.Stackable && (collision == null || !collision.ThroughFurni.Contains(item.Id)));

        return new(height, canStack, false);
    }

    // Furni To User moves the furni onto a user on the door tile, even where the heightmap marks that tile 'x'. Other placement keeps the door tile closed.
    internal bool IsWiredDoorLanding(Point point, Plus.HabboHotel.Items.Wired.Modern.WiredCollisionPolicy? collision) =>
        collision?.OntoDoor == true && point.X == Model.DoorX && point.Y == Model.DoorY;

    internal static short EncodePlacement(PlacementTile tile) => (short)(Math.Clamp((int)Math.Round(tile.PlacementZ * 256), 0, 0x3fff)
        | (tile.CanStack ? 0 : 0x4000));

    /// <summary>The height map value of a tile as the clients have it.</summary>
    internal short ClientTileValue(int x, int y) => EncodePlacement(ResolvePlacement(x, y));

    public short[,] PlacementHeightMap()
    {
        lock (_placementLock) {
            var result = new short[Model.MapSizeX, Model.MapSizeY];

            for (var y = 0; y < Model.MapSizeY; y++) {
                for (var x = 0; x < Model.MapSizeX; x++) {
                    result[x, y] = EncodePlacement(ResolvePlacement(x, y));
                }
            }

            return result;
        }
    }

    internal IReadOnlyList<HeightMapUpdateComposer.Tile> RebuildPlacementUpdates()
    {
        lock (_placementLock) {
            if (_placementClosed) {
                return Array.Empty<HeightMapUpdateComposer.Tile>();
            }

            var changed = new List<HeightMapUpdateComposer.Tile>();

            foreach (var point in _placementDirty.OrderBy(tile => tile.Y).ThenBy(tile => tile.X)) {
                if (!ValidTile(point.X, point.Y)) {
                    continue;
                }

                var value = EncodePlacement(ResolvePlacement(point.X, point.Y));
                // Before the first mutation the projection is the model's floor with no furniture.
                var previous = _placementMap.TryGetValue(point, out var stored) ? stored
                    : EncodePlacement(new(Model.SqFloorHeight[point.X, point.Y], point.X < StaticModel.MapSizeX && point.Y < StaticModel.MapSizeY && StaticModel.SqState[point.X, point.Y] != SquareState.Blocked, false));
                _placementMap[point] = value;

                if (value != previous) {
                    changed.Add(new(point.X, point.Y, value));
                }
            }

            _placementDirty.Clear();

            return changed;
        }
    }

    internal void NotifyPlacementState(Item item)
    {
        lock (_placementLock) {
            if (_placementClosed) {
                return;
            }

            foreach (var point in item.OccupiedTiles) {
                _placementDirty.Add(point);
            }
        }

        FlushPlacementUpdates();
    }

    public void FlushPlacementUpdates()
    {
        lock (_placementLock) {
            if (_placementClosed) {
                return;
            }

            var changed = RebuildPlacementUpdates();
            var resized = _placementWidth != Model.MapSizeX || _placementHeight != Model.MapSizeY;
            _placementWidth = Model.MapSizeX;
            _placementHeight = Model.MapSizeY;

            if (changed.Count != 0 || resized) {
                // Byte-sized delta counts/coordinates cannot represent larger maps.
                var full = resized || changed.Any(tile => tile.X > byte.MaxValue || tile.Y > byte.MaxValue);
                // Reuse unchanged cell heights instead of resolving every furniture stack for every move.
                // Clone before patching: queued full snapshots must remain immutable for reentrant delivery.
                var snapshot = _placementSnapshot;

                if (snapshot == null || resized) {
                    snapshot = PlacementHeightMap();
                }
                else {
                    snapshot = (short[,])snapshot.Clone();

                    foreach (var tile in changed) {
                        snapshot[tile.X, tile.Y] = tile.Value;
                    }
                }

                _placementSnapshot = snapshot;
                _placementOutbound.Enqueue(new(++_placementVersion, snapshot, full ? null : changed.ToArray(), CapturePlacementVisits()));
            }
        }

        DrainPlacementUpdates();
    }

    private void MarkPlacementDirty(Point point)
    {
        lock (_placementLock) {
            if (!_placementClosed) {
                _placementDirty.Add(point);
            }
        }
    }

    internal void SendPlacementHeightMap(GameClient session)
    {
        var hiddenTiles = FurniVisibility.HiddenTiles(_placementRoom);

        lock (_placementLock) {
            if (_placementClosed) {
                return;
            }

            var visits = CapturePlacementVisits();

            if (visits.Length == 0) {
                return;
            }

            var heights = PlacementHeightMap();

            // The entry marks the tiles of a hider that is on as 0xFFFF.
            foreach (var (x, y) in hiddenTiles) {
                heights[x, y] = -1;
            }

            _placementOutbound.Enqueue(new(++_placementVersion, heights, null, visits, session));
        }

        DrainPlacementUpdates();
    }

    // Capture visit identities with the projection under _placementLock; client lookup belongs to delivery.
    private RoomUser[] CapturePlacementVisits() => _placementRoom.GetRoomUserManager()?.GetRoomUsers().ToArray() ?? [];

    private bool IsCurrentPlacementRecipient(PlacementRecipient recipient)
    {
        lock (_placementLock) {
            if (_placementClosed || _placementRoom.MDisposed || !recipient.Session.IsAuthenticated
                || !ReferenceEquals(recipient.Session.GetHabbo()?.CurrentRoom, _placementRoom)) {
                return false;
            }

            return ReferenceEquals(_placementRoom.GetRoomUserManager()?.GetRoomUserByVirtualId(recipient.Visit.VirtualId), recipient.Visit);
        }
    }

    internal void ClosePlacementUpdates()
    {
        lock (_placementLock) {
            _placementClosed = true;
            _placementOutbound.Clear();
            _placementDirty.Clear();
        }
    }

    private void DrainPlacementUpdates()
    {
        // A recursive caller must leave delivery to a later flush after its mutation completes.
        if (Monitor.IsEntered(_placementLock)) {
            return;
        }

        lock (_placementLock) {
            // Never wait for a sender: synchronous disconnect can be waiting for the caller's Wired lock.
            if (_placementClosed || _placementSending) {
                return;
            }

            _placementSending = true;
        }

        while (true) {
            PlacementDelivery delivery;

            lock (_placementLock) {
                if (_placementClosed || !_placementOutbound.TryDequeue(out delivery!)) {
                    _placementSending = false;

                    return;
                }

                // A full latest snapshot replaces consecutive superseded broadcasts, including their deltas.
                // Entry snapshots keep their place in the queue and are never discarded.
                while (!delivery.Entry && _placementOutbound.TryPeek(out var next)
                    && !next.Entry && next.Version > delivery.Version) {
                    delivery = _placementOutbound.Dequeue() with { Changes = null };
                }

                if (delivery.Version <= _placementDeliveredVersion) {
                    continue;
                }

                _placementDeliveredVersion = delivery.Version;
            }

            try {
                // Enumerate eligibility immediately before each client's send, including every delta chunk.
                // A client can leave while an earlier recipient's synchronous send callback is still running.
                var recipients = delivery.Visits.Select(visit => (Session: visit.GetClient(), Visit: visit))
                    .Where(pair => pair.Session != null && (delivery.EntrySession == null || ReferenceEquals(pair.Session, delivery.EntrySession)))
                    .Select(pair => new PlacementRecipient(pair.Session!, pair.Visit)).ToArray();
                var currentClients = recipients.Where(IsCurrentPlacementRecipient).Select(recipient => recipient.Session);
                bool CanSend(GameClient client) => recipients.Any(recipient => ReferenceEquals(recipient.Session, client)
                    && IsCurrentPlacementRecipient(recipient));
                bool SupportsDelta(GameClient client) => client.Revision?.InternalIdToOutgoingIdMapping
                    .ContainsKey(Plus.Communication.Packets.Outgoing.ServerPacketHeader.HeightMapUpdateComposer) == true;

                if (delivery.Changes != null) {
                    foreach (var chunk in delivery.Changes.Chunk(byte.MaxValue)) {
                        GameClient.SendBroadcast(new HeightMapUpdateComposer(chunk), currentClients.Where(SupportsDelta), CanSend);
                    }
                }

                var needsFull = currentClients.Where(client => client.Revision?.InternalIdToOutgoingIdMapping
                    .ContainsKey(Plus.Communication.Packets.Outgoing.ServerPacketHeader.HeightMapComposer) == true
                    && (delivery.Changes == null || !SupportsDelta(client)));
                GameClient.SendBroadcast(new HeightMapComposer(delivery.Heights), needsFull, CanSend);
            }
            catch (Exception error) {
                // Send failures cannot roll back a completed mutation or stop later queued snapshots.
                ExceptionLogger.LogException(error);
            }
        }
    }

    internal Item? WalkMagicAt(int x, int y) => x == Model.DoorX && y == Model.DoorY ? null
        : GetCoordinatedItems(new(x, y)).Where(item => item.Definition.InteractionType == InteractionType.WalkMagicTile)
            .OrderByDescending(item => item.GetZ).ThenByDescending(item => item.Id).FirstOrDefault();

    private bool IgnoreStacktool(Item item) => item.Definition.InteractionType == InteractionType.Stacktool
        && _settings.TryGetValue("pathfinding.stacktool_legacy_collision", "1") == "0";
}
