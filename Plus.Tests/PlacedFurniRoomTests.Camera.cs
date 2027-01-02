using System.Buffers.Binary;
using System.Buffers.Text;
using Plus.Communication.Packets.Outgoing;
using Plus.HabboHotel.Camera;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.Wired;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Users;
using Xunit;

namespace Plus.Tests;

public partial class PlacedFurniRoomTests
{
    [Fact]
    public void APhotoHasThePacketsOfARoomEntryAndEveryUser()
    {
        var owner = AdmitOwner();
        var visitor = new TestClient();
        visitor.SetHabbo(new Habbo { Id = 9, Username = "visitor", CurrentRoom = _room, Access = UserAccess.Empty });
        visitor.GetHabbo().IgnoresComponent = new([]);
        Assert.True(_room.GetRoomUserManager().AddAvatarToRoom(visitor));
        var guest = _room.GetRoomUserManager().GetRoomUserByHabbo(9)!;
        owner.DanceId = 3;
        owner.UpdateNeeded = true;
        guest.UpdateNeeded = true;
        visitor.Packets.Clear();
        _room.SendObjects(visitor);

        var packets = ReadFrames(CameraRoomPackets.Encode(_room.DescribeNow()));

        foreach (var header in new[] { ServerPacketHeader.FloorHeightMapComposer, ServerPacketHeader.ObjectsComposer, ServerPacketHeader.ItemsComposer }) {
            Assert.Equal(Assert.Single(visitor.Packets, packet => packet.Header == header).Body, Assert.Single(packets, packet => packet.Header == header).Body);
        }

        var statuses = ReadUserUpdateWire(Assert.Single(packets, packet => packet.Header == ServerPacketHeader.UserUpdateComposer).Body);
        Assert.Equal([owner.VirtualId, guest.VirtualId], statuses.Select(status => status.Index).Order());
        Assert.Single(packets, packet => packet.Header == ServerPacketHeader.DanceComposer);
        Assert.Single(packets, packet => packet.Header == ServerPacketHeader.RoomEntryTileComposer);
    }

    [Fact]
    public void APhotoLeavesOutHiddenWired()
    {
        AdmitOwner();
        var wired = Furni(50, InteractionType.WiredTrigger, WiredBoxType.TriggerWalkOnFurni);
        var chair = Furni(51, InteractionType.None, WiredBoxType.None);
        Assert.True(_room.GetRoomItemHandler().SetFloorItem(null, wired, 1, 1, 0, true, false, false));
        Assert.True(_room.GetRoomItemHandler().SetFloorItem(null, chair, 2, 1, 0, true, false, false));
        _room.HideWired = true;

        Assert.Equal([chair.Id], CameraSnapshotBuilder.Capture(_room, _client.GetHabbo()).Items.Select(item => item.Id));
    }

    private static List<(uint Header, byte[] Body)> ReadFrames(string text)
    {
        var bytes = Base64Url.DecodeFromChars(text).AsSpan();
        var packets = new List<(uint, byte[])>();

        while (bytes.Length > 0) {
            var length = BinaryPrimitives.ReadInt32BigEndian(bytes);
            packets.Add((BinaryPrimitives.ReadUInt16BigEndian(bytes[4..]), bytes[6..(length + 4)].ToArray()));
            bytes = bytes[(length + 4)..];
        }

        return packets;
    }
}
