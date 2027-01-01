using System.Buffers.Binary;
using Plus.Communication.Packets.Incoming.Rooms.Avatar;
using Plus.Communication.Packets.Outgoing;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.Wired;
using Xunit;

namespace Plus.Tests;

public partial class PlacedFurniRoomTests
{
    [Fact]
    public async Task WalkingOffAnAlreadyResetTrampolineDoesNotCancelAPendingHandClear()
    {
        _room.RoomBlockingEnabled = true;
        var trampoline = EffectFurni(10, Trampoline, 2, 1);
        EffectActor(1, 1);
        var (holder, visitor) = EffectVisitor(2, 2);
        await Walk(visitor, 2, 1);
        Tick(visitor);
        Tick(visitor);

        // A second player crosses the same trampoline and resets it while the holder stays on it.
        Assert.True(_room.GetRoomItemHandler().SetFloorItem(null!, Furni(30, InteractionType.None, WiredBoxType.None), 2, 0, 0, true, false, false));
        Assert.True(_room.GetRoomItemHandler().SetFloorItem(null!, Furni(31, InteractionType.None, WiredBoxType.None), 2, 2, 0, true, false, false));
        await Walk(3, 1);
        Tick(visitor);
        Tick(visitor);
        Tick(visitor);
        Assert.Equal("0", trampoline.LegacyDataString);
        Assert.NotNull(holder.EffectFurniStay);

        var delivered = new List<(int Avatar, int Item)>();
        _client.SendCallback = args =>
        {
            var bytes = args.MemoryBuffer.Span;

            if (BinaryPrimitives.ReadUInt16BigEndian(bytes[4..]) == ServerPacketHeader.CarryObjectComposer) {
                delivered.Add((BinaryPrimitives.ReadInt32BigEndian(bytes[6..]), BinaryPrimitives.ReadInt32BigEndian(bytes[10..])));
            }

            return false;
        };

        holder.CarryItem(108);
        Assert.Equal((holder.VirtualId, 108), Assert.Single(delivered));
        await Walk(visitor, 1, 2);

        // Complete the walk-off after the drop cleared the hand but before the other viewer queues its packet.
        var walkedOff = false;
        _client.BeforeCapture = header =>
        {
            if (header == ServerPacketHeader.CarryObjectComposer) {
                _client.BeforeCapture = null;
                Tick(visitor);
                walkedOff = holder.EffectFurniStay == null;
            }
        };

        await new DropHandItemEvent().Parse(_room, visitor, ClientPacket());
        Assert.True(walkedOff);
        Tick(visitor);
        Assert.Equal((0, 0), (holder.CarryItemId, holder.CarryTimer));
        Assert.Equal([(holder.VirtualId, 108), (holder.VirtualId, 0)], delivered);
    }
}
