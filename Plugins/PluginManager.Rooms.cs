using System.Globalization;
using Plus.Plugin.Protocol;

namespace Plus.Plugins;

internal sealed partial class PluginManager
{
    private const int MostFurniPerBatch = 100;
    private const int HighestTileCoordinate = 1023;
    private const double HighestFurniHeight = 40.0;
    private const int LongestFurniState = 64;
    private const int ShortestRoomName = 3;
    private const int LongestRoomName = 25;
    private const int LongestModelOrItemName = 100;

    /// <summary>A snapshot goes to the plugin in one message. It must stay far below the send queue of the channel.</summary>
    private const int MostSnapshotBytes = 1024 * 1024;

    private static readonly CallOutcome BadBatchSize = new(CallStatus.Invalid, $"A batch has 1 to {MostFurniPerBatch} furni.");

    /// <summary>Runs a call of the rooms API of plugins. The values are checked like the values of a client.</summary>
    private async Task<(CallOutcome Outcome, byte[] Answer)> RoomCallAsync(Entry member, Call call)
    {
        switch (call.Kind) {
            case CallKind.RoomFind:
                var find = WireCodec.Decode<RoomQuery>(call.Body);

                return find.RoomId > 0 && await _environment.FindRoomAsync(find.RoomId) is { } room ? (CallStatus.Ok, WireCodec.Encode(room)) : (CallStatus.NotFound, []);
            case CallKind.RoomSnapshot:
                var query = WireCodec.Decode<RoomQuery>(call.Body);

                if (query.RoomId <= 0 || await _environment.SnapshotRoomAsync(query.RoomId) is not { } snapshot) {
                    return (new(CallStatus.NotFound, "The room does not exist or is not loaded."), []);
                }

                var bytes = WireCodec.Encode(snapshot);

                return bytes.Length > MostSnapshotBytes
                    ? (new CallOutcome(CallStatus.Invalid, "The room is too large for one snapshot. A snapshot holds at most 1 MB, which is about 10,000 furni."), [])
                    : (CallStatus.Ok, bytes);
            case CallKind.RoomPlace:
                var place = WireCodec.Decode<FurniPlaceBatch>(call.Body);

                return await BatchAsync(member, place.RoomId, place.PlayerId, place.Furni.Length, CheckPlacements(place.Furni), () => _environment.PlaceFurniAsync(place), "placed");
            case CallKind.RoomMove:
                var move = WireCodec.Decode<FurniMoveBatch>(call.Body);

                return await BatchAsync(member, move.RoomId, move.PlayerId, move.Furni.Length, CheckMoves(move.Furni), () => _environment.MoveFurniAsync(move), "moved");
            case CallKind.RoomPickUp:
                var pick = WireCodec.Decode<FurniPickUpBatch>(call.Body);
                var picks = pick.FurniIds.All(id => id > 0) ? (CallOutcome?)null : new CallOutcome(CallStatus.Invalid, "Each furni needs an id above zero.");

                return await BatchAsync(member, pick.RoomId, pick.PlayerId, pick.FurniIds.Length, picks, () => _environment.PickUpFurniAsync(pick), "picked up");
            case CallKind.RoomCreate:
                var creation = WireCodec.Decode<RoomCreation>(call.Body);

                if (CheckRoomName(creation.Name) is { } badName) {
                    return (badName, []);
                }

                if (creation.Model.Length is 0 or > LongestModelOrItemName) {
                    return (new(CallStatus.Invalid, "The hotel has no room model with this name."), []);
                }

                if (creation.OwnerId <= 0) {
                    return (CallStatus.NotFound, []);
                }

                var (created, roomId) = await _environment.CreateRoomAsync(creation);

                if (created.Status != CallStatus.Ok) {
                    return (created, []);
                }

                Audit(member.Manifest.Id, $"created room {roomId} '{creation.Name}' for player {creation.OwnerId}");

                return (created, WireCodec.Encode(new RoomQuery(roomId)));
            case CallKind.RoomCopy:
                var copy = WireCodec.Decode<RoomCopyRequest>(call.Body);

                if (CheckRoomName(copy.Name) is { } badCopyName) {
                    return (badCopyName, []);
                }

                if (copy.RoomId <= 0 || copy.NewOwnerId <= 0) {
                    return (CallStatus.NotFound, []);
                }

                var (copied, answer) = await _environment.CopyRoomAsync(copy, _options.CopyKeepsValuables);

                if (copied.Status != CallStatus.Ok) {
                    return (copied, []);
                }

                Audit(member.Manifest.Id, $"copied room {copy.RoomId} to room {answer.RoomId} for player {copy.NewOwnerId} with {answer.FurniCopied} furni, {answer.FurniLeftOut} left out");

                return (copied, WireCodec.Encode(answer));
            case CallKind.RoomSetOwner:
                var owner = WireCodec.Decode<RoomOwnerChange>(call.Body);

                return owner.RoomId <= 0 || owner.NewOwnerId <= 0
                    ? (CallStatus.NotFound, [])
                    : Audited(member, await _environment.SetRoomOwnerAsync(owner), $"gave room {owner.RoomId} to player {owner.NewOwnerId}");
            case CallKind.RoomSendPlayer:
                var send = WireCodec.Decode<PlayerSend>(call.Body);

                return send.PlayerId <= 0 || send.RoomId <= 0
                    ? (CallStatus.NotFound, [])
                    : Audited(member, await _environment.SendPlayerAsync(send), $"sent player {send.PlayerId} to room {send.RoomId}");
            default:
                var definition = WireCodec.Decode<FurniDefinitionQuery>(call.Body);

                if (definition.ItemName.Length > LongestModelOrItemName) {
                    return (new(CallStatus.Invalid, $"An item name has at most {LongestModelOrItemName} characters."), []);
                }

                return (definition.Id > 0 || definition.Id == 0 && definition.ItemName.Length > 0) && await _environment.FurniDefinitionAsync(definition.Id, definition.ItemName) is { } found
                    ? (CallStatus.Ok, WireCodec.Encode(found))
                    : (CallStatus.NotFound, []);
        }
    }

    /// <summary>Runs a batch for a player in a room and writes down what was done, also when only a part was done.</summary>
    private async Task<(CallOutcome Outcome, byte[] Answer)> BatchAsync(Entry member, int roomId, int playerId, int count, CallOutcome? refused,
        Func<Task<(CallOutcome Outcome, BatchAnswer Answer)>> run, string done)
    {
        if (count is < 1 or > MostFurniPerBatch) {
            return (BadBatchSize, []);
        }

        if (refused is { } outcome) {
            return (outcome, []);
        }

        if (roomId <= 0 || playerId <= 0) {
            return (CallStatus.NotFound, []);
        }

        var (ran, answer) = await run();

        if (ran.Status != CallStatus.Ok) {
            return (ran, []);
        }

        if (answer.Done > 0) {
            Audit(member.Manifest.Id, $"{done} {answer.Done} of {count} furni for player {playerId} in room {roomId}");
        }

        return (ran, WireCodec.Encode(answer));
    }

    private static CallOutcome? CheckPlacements(FurniPlaceRow[] furni) =>
        furni.All(item => item.DefinitionId > 0 && IsTile(item.X, item.Y) && IsRotation(item.Rotation) && IsStateAndHeight(item.State, item.HasHeight, item.Height))
            ? null
            : new CallOutcome(CallStatus.Invalid, string.Create(CultureInfo.InvariantCulture,
                $"Each furni needs a definition id above zero, a tile from 0 to {HighestTileCoordinate}, a rotation from 0 to 7, a state of at most {LongestFurniState} characters and a height from 0 to {HighestFurniHeight}."));

    private static CallOutcome? CheckMoves(FurniMoveRow[] furni) =>
        furni.All(item => item.FurniId > 0 && IsTile(item.X, item.Y) && IsRotation(item.Rotation) && IsStateAndHeight(item.State, item.HasHeight, item.Height))
            ? null
            : new CallOutcome(CallStatus.Invalid, string.Create(CultureInfo.InvariantCulture,
                $"Each furni needs an id above zero, a tile from 0 to {HighestTileCoordinate}, a rotation from 0 to 7, a state of at most {LongestFurniState} characters and a height from 0 to {HighestFurniHeight}."));

    private static bool IsStateAndHeight(string state, bool hasHeight, double height) =>
        state.Length <= LongestFurniState && (!hasHeight || double.IsFinite(height) && height is >= 0 and <= HighestFurniHeight);

    private static bool IsTile(int x, int y) => x is >= 0 and <= HighestTileCoordinate && y is >= 0 and <= HighestTileCoordinate;

    private static bool IsRotation(int rotation) => rotation is >= 0 and <= 7;

    /// <summary>The length rule of room creation. The hotel then filters the name and checks it again.</summary>
    private static CallOutcome? CheckRoomName(string name) =>
        name.Trim().Length is >= ShortestRoomName and <= LongestRoomName && name.Length <= LongestRoomName
            ? null
            : new CallOutcome(CallStatus.Invalid, $"A room name has {ShortestRoomName} to {LongestRoomName} characters.");
}
