using Plus.Communication.Packets;
using Plus.Communication.Packets.Outgoing.Rooms.Avatar;
using Plus.Communication.Packets.Outgoing.Rooms.Engine;
using Plus.Communication.Packets.Outgoing.Rooms.FloorPlan;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.AreaHide;

namespace Plus.HabboHotel.Rooms;

public partial class Room
{
    internal IEnumerable<IServerPacket> DescribeSurfaces()
    {
        if (GetGameMap()?.Model is { } model) {
            yield return new RoomEntryTileComposer(model.DoorX, model.DoorY, model.DoorOrientation);
        }

        if (Wallpaper != "0.0") {
            yield return new RoomPropertyComposer("wallpaper", Wallpaper);
        }

        if (Floor != "0.0") {
            yield return new RoomPropertyComposer("floor", Floor);
        }

        yield return new RoomPropertyComposer("landscape", Landscape);
    }

    /// <summary>
    /// The room as its users see it now. A room entry leaves out the entrant and every user whose status is still due; this has them all.
    /// </summary>
    internal IReadOnlyList<IServerPacket> DescribeNow()
    {
        var users = _roomUserManager.GetUserList().Where(user => user != null).ToArray();
        var floor = RoomFurnitureSnapshot.Capture([.. VisibleFloorItems], OwnerId, OwnerName);
        var walls = RoomFurnitureSnapshot.Capture([.. VisibleWallItems], OwnerId, OwnerName);

        return
        [
            .. DescribeSurfaces(),
            .. DescribeFloorPlan(),
            new UsersComposer(_userSnapshots.Capture(users)),
            .. GetWired()?.DescribeVisualizationState() ?? [],
            .. users.SelectMany(DescribeActivity),
            .. users.Where(user => user.Hand.Snapshot is { Active: true }).Select(user => new CarryObjectComposer(user.VirtualId, user.Hand.Snapshot.Id)),
            new UserUpdateComposer(RoomUserStatusSnapshot.Capture(users)),
            .. users.Where(ShowsEffect).Select(user => new AvatarEffectComposer(user.VirtualId, user.ShownEffect)),
            new ObjectsComposer(floor),
            new ItemsComposer(walls)
        ];
    }

    private IEnumerable<IServerPacket> DescribeFloorPlan()
    {
        var map = GetGameMap();
        var presentation = map.StaticModel.Presentation;

        yield return new FloorHeightMapComposer(map.Model.GetRelativeHeightmap(), map.StaticModel.WallHeight, presentation.HalfScale,
            AreaHideState.EntryHides(this), cameraX: presentation.CameraX, cameraY: presentation.CameraY, cameraZ: presentation.CameraZ);
        yield return new RoomVisualizationSettingsComposer(WallThickness, FloorThickness, Convert.ToBoolean(Hidewall));
    }

    private static IEnumerable<IServerPacket> DescribeActivity(RoomUser user)
    {
        if (user.IsBot && user.BotData.DanceId > 0) {
            yield return new DanceComposer(user.VirtualId, user.BotData.DanceId);
        }
        else if (!user.IsBot && !user.IsPet && user.IsDancing) {
            yield return new DanceComposer(user.VirtualId, user.DanceId);
        }

        if (user.IsAsleep) {
            yield return new SleepComposer(user.VirtualId, true);
        }
    }

    private static bool ShowsEffect(RoomUser user) => !user.IsBot && user.ShownEffect > 0 || user.WiredEffect > 0;
}
