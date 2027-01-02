using System.Buffers.Binary;
using System.Buffers.Text;
using Plus.Communication.Flash;
using Plus.Communication.Packets;
using Plus.Communication.Packets.Outgoing.Groups;
using Plus.Communication.Packets.Outgoing.Users;
using Plus.HabboHotel.Groups;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Users;

namespace Plus.HabboHotel.Camera;

/// <summary>
/// The room in the packets that a client in it gets, so a client build draws a photo with the code that draws its room.
/// Base64url keeps the text free of "//", which the renderer refuses in a scene.
/// </summary>
internal static class CameraRoomPackets
{
    private const int HeaderLength = 6;
    private const int LengthField = 4;

    public static string Capture(Room room, Habbo photographer) => Encode(
    [
        new BlockListComposer([.. photographer.Blocks.Blocked]),
        .. room.Groups is { } groups ? [new BadgeEditorPartsComposer(BadgeEditorPresentation.Capture(groups))] : Array.Empty<IServerPacket>(),
        .. room.DescribeNow()
    ]);

    internal static string Encode(IEnumerable<IServerPacket> packets)
    {
        using var stream = PlusMemoryStream.GetStream();
        var header = new byte[HeaderLength];

        foreach (var packet in packets) {
            var start = stream.Position;
            packet.Compose(new FlashOutgoingPacket(stream));
            var end = stream.Position;
            BinaryPrimitives.WriteInt32BigEndian(header, (int)(end - start) - LengthField);
            BinaryPrimitives.WriteInt16BigEndian(header.AsSpan(LengthField), (short)packet.MessageId);
            stream.Position = start;
            stream.Write(header);
            stream.Position = end;
        }

        return Base64Url.EncodeToString(stream.GetBuffer().AsSpan(0, (int)stream.Length));
    }
}
