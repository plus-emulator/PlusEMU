using System.Buffers.Binary;
using Plus.Communication.Flash;
using Plus.Communication.Packets.Outgoing;
using Plus.HabboHotel.Quests;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Users;
using Xunit;

namespace Plus.Tests;

public partial class PlacedFurniRoomTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EachHandNotificationIdentifiesItsOwnGift(bool overlap)
    {
        var first = LegacyRider();
        first.CarryItemId = 7;
        first.CarryTimer = 20;
        var second = AddHandTarget(1, 1);
        second.CarryItemId = 5;
        second.CarryTimer = 20;
        var receiver = new TestClient();
        receiver.SetHabbo(new Habbo { Id = 13, Username = "receiver", CurrentRoom = _room });
        using var release = new ManualResetEventSlim(false);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var rewards = new TestRewardProgress((_, _, _) =>
        {
            if (overlap && started.TrySetResult()) {
                Assert.True(release.Wait(TimeSpan.FromSeconds(10)));
            }
        });
        var target = new RoomUser(13, RoomId, 13, _room, receiver, TestChatEmotions.Unused, rewards) { X = 1, Y = 0 };
        Assert.True(LegacyUsers().TryAdd(13, target));
        var service = new RoomAvatarActionService(TimeProvider.System, null!, null!);
        var sending = Task.Run(() => service.GiveHandItem(_room, _client, 13));

        if (overlap) {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }
        else {
            await sending;
        }

        try {
            service.GiveHandItem(_room, second.GetClient()!, 13);
        }
        finally {
            release.Set();
        }

        await sending;
        var receipts = receiver.Packets.Where(p => p.Header == ServerPacketHeader.HandItemReceivedComposer).Select(p =>
        {
            var body = new FlashIncomingPacket { Buffer = p.Body };

            return (body.ReadInt(), body.ReadInt());
        }).OrderBy(x => x.Item1).ToArray();
        Assert.Equal(5, target.CarryItemId);
        Assert.Equal(new[] { (first.VirtualId, 7), (second.VirtualId, 5) }, receipts);
        Assert.Equal((0, 0), (first.CarryItemId, second.CarryItemId));
        Assert.Equal(2, rewards.Calls.Count);
    }

    [Theory]
    [InlineData(7)]
    [InlineData(5)]
    public void HandItemGivenDuringARewardSurvivesTheEarlierTransfer(int replacement)
    {
        var actor = LegacyRider();
        actor.CarryItem(7);
        var target = AddHandTarget(rewards: new TestRewardProgress((_, _, _) => actor.CarryItem(replacement)));

        new RoomAvatarActionService(TimeProvider.System, null!, null!).GiveHandItem(_room, _client, 9);

        Assert.Equal((replacement, 240), (actor.CarryItemId, actor.CarryTimer));
        Assert.Equal((7, 240), (target.CarryItemId, target.CarryTimer));
        Assert.Equal(3, _client.Sent.Count);
    }

    [Fact]
    public void TheSameHandItemCannotAlsoBeGivenToAPetDuringAReward()
    {
        var actor = LegacyRider();
        actor.CarryItem(7);
        LegacyHorse(1, 0);
        var actions = new RoomAvatarActionService(TimeProvider.System, null!, null!);
        var rewards = new TestRewardProgress((_, _, _) =>
        {
            actions.GiveHandItemToPet(_room, _client, 50);
            Assert.Equal(7, actor.CarryItemId);
        });
        var target = AddHandTarget(rewards: rewards);

        actions.GiveHandItem(_room, _client, 9);

        Assert.Equal((0, 7), (actor.CarryItemId, target.CarryItemId));
        Assert.Single(rewards.Calls);
    }

    [Fact]
    public void ANewVisitDuringTheCoffeeQuestCancelsTheHandItemTransfer()
    {
        var actor = LegacyRider();
        actor.CarryItem(8);
        var target = AddHandTarget();
        var replacement = new RoomUser(9, RoomId, 9, _room, target.GetClient(), TestChatEmotions.Unused, TestRewardProgress.Unused);
        var quests = Proxy<IQuestManager>((_, _) =>
        {
            LegacyUsers()[9] = replacement;

            return null;
        });

        new RoomAvatarActionService(TimeProvider.System, quests, null!).GiveHandItem(_room, _client, 9);

        Assert.Equal((8, 0, 0), (actor.CarryItemId, target.CarryItemId, replacement.CarryItemId));
        Assert.Single(_client.Sent);
        Assert.Empty(Assert.IsType<TestClient>(target.GetClient()).Sent);
    }

    [Fact]
    public void AHandItemReceiptCannotReachANewVisitOnTheSameSession()
    {
        var actor = LegacyRider();
        actor.CarryItem(7);
        var target = AddHandTarget();
        var receiver = Assert.IsType<TestClient>(target.GetClient());
        var delivered = new List<uint>();
        receiver.BeforeCapture = header =>
        {
            if (header == ServerPacketHeader.HandItemReceivedComposer) {
                LegacyUsers()[9] = new RoomUser(9, RoomId, 9, _room, receiver, TestChatEmotions.Unused, TestRewardProgress.Unused);
            }
        };
        receiver.SendCallback = args =>
        {
            delivered.Add(BinaryPrimitives.ReadUInt16BigEndian(args.MemoryBuffer.Span[4..]));

            return false;
        };

        new RoomAvatarActionService(TimeProvider.System, null!, null!).GiveHandItem(_room, _client, 9);

        Assert.NotSame(target, LegacyUsers()[9]);
        Assert.Equal(new[] { ServerPacketHeader.CarryObjectComposer, ServerPacketHeader.CarryObjectComposer }, delivered);
    }

    [Fact]
    public void AHandItemExpiresOnTheLastTickAndCannotOverwriteItsReplacementDuringDelivery()
    {
        var actor = LegacyRider();
        actor.CarryItem(7);

        for (var tick = 0; tick < 239; tick++) {
            actor.Hand.Tick();
        }

        Assert.Equal((7, 1), (actor.CarryItemId, actor.CarryTimer));
        Assert.Single(_client.Sent);
        var delivered = new List<int>();
        _client.BeforeCapture = _ =>
        {
            _client.BeforeCapture = null;
            actor.CarryItem(5);
        };
        _client.SendCallback = args =>
        {
            delivered.Add(BinaryPrimitives.ReadInt32BigEndian(args.MemoryBuffer.Span[10..]));

            return false;
        };

        actor.Hand.Tick();

        Assert.Equal((5, 240), (actor.CarryItemId, actor.CarryTimer));
        Assert.Equal(5, Assert.Single(delivered));
    }

    [Fact]
    public void TwoPendingRoomEntriesCannotDelayTheGiftUntilAfterItsReceipt()
    {
        var receiver = AdmitOwner();
        receiver.CarryItem(5);
        var giver = AddHandTarget(receiver.X, receiver.Y);
        var first = AddMysteryGuest(10, "first");
        var second = AddMysteryGuest(11, "second");
        var delivered = new List<(uint Header, int Avatar, int Item)>();
        first.BeforeCapture = header =>
        {
            if (header == ServerPacketHeader.CarryObjectComposer) {
                first.BeforeCapture = null;
                _room.SendObjects(second);
            }
        };
        second.BeforeCapture = header =>
        {
            if (header == ServerPacketHeader.CarryObjectComposer) {
                second.BeforeCapture = null;
                giver.CarryItem(7);
                _client.SendCallback = args =>
                {
                    var bytes = args.MemoryBuffer.Span;
                    uint header = BinaryPrimitives.ReadUInt16BigEndian(bytes[4..]);

                    if (header is ServerPacketHeader.CarryObjectComposer or ServerPacketHeader.HandItemReceivedComposer) {
                        delivered.Add((header, BinaryPrimitives.ReadInt32BigEndian(bytes[6..]), BinaryPrimitives.ReadInt32BigEndian(bytes[10..])));
                    }

                    return false;
                };
                new RoomAvatarActionService(TimeProvider.System, null!, null!).GiveHandItem(_room, giver.GetClient()!, receiver.HabboId);
            }
        };

        _room.SendObjects(first);

        Assert.Equal([
            (ServerPacketHeader.CarryObjectComposer, receiver.VirtualId, 7),
            (ServerPacketHeader.CarryObjectComposer, giver.VirtualId, 0),
            (ServerPacketHeader.HandItemReceivedComposer, giver.VirtualId, 7)
        ], delivered);
    }

    [Theory]
    [InlineData(false, 7)]
    [InlineData(true, 5)]
    public void ALateJoinerSeesOnlyTheCurrentHandItem(bool replaceDuringEntry, int expected)
    {
        var actor = AdmitOwner();
        actor.CarryItem(7);
        var visitor = LateJoiner();
        var delivered = new List<int>();
        visitor.BeforeCapture = header =>
        {
            if (replaceDuringEntry && header == ServerPacketHeader.CarryObjectComposer) {
                visitor.BeforeCapture = null;
                actor.CarryItem(5);
            }
        };
        visitor.SendCallback = args =>
        {
            var bytes = args.MemoryBuffer.Span;

            if (BinaryPrimitives.ReadUInt16BigEndian(bytes[4..]) == ServerPacketHeader.CarryObjectComposer) {
                delivered.Add(BinaryPrimitives.ReadInt32BigEndian(bytes[10..]));
            }

            return false;
        };

        _room.SendObjects(visitor);

        Assert.Equal(expected, Assert.Single(delivered));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void AHandItemReplacedInsideTheSendIsCorrectedOnlyForTheSameVisit(bool onEntry, bool leave)
    {
        var actor = AdmitOwner();

        if (onEntry) {
            actor.CarryItem(7);
        }

        var visitor = LateJoiner();
        var visit = _room.GetRoomUserManager().GetRoomUserByHabbo(9)!;
        var delivered = new List<int>();
        visitor.SendCallback = args =>
        {
            var bytes = args.MemoryBuffer.Span;

            if (BinaryPrimitives.ReadUInt16BigEndian(bytes[4..]) != ServerPacketHeader.CarryObjectComposer) {
                return false;
            }

            var item = BinaryPrimitives.ReadInt32BigEndian(bytes[10..]);

            if (item == 7) {
                actor.CarryItem(5);

                if (leave) {
                    LegacyUsers()[visit.VirtualId] = new RoomUser(9, RoomId, visit.VirtualId, _room, visitor,
                        TestChatEmotions.Unused, TestRewardProgress.Unused);
                }
            }

            delivered.Add(item);

            return false;
        };

        if (onEntry) {
            _room.SendObjects(visitor);
        }
        else {
            actor.CarryItem(7);
        }

        Assert.Equal((5, 240), (actor.CarryItemId, actor.CarryTimer));
        Assert.Equal(leave ? new[] { 5, 7 } : new[] { 5, 7, 5 }, delivered);
    }

    [Fact]
    public void GivingCoffeeToYourselfStillProgressesTheQuestAndEmptiesTheHand()
    {
        var actor = LegacyRider();
        actor.CarryItem(8);
        actor.DanceId = 1;
        _client.Packets.Clear();
        var progressed = false;
        var quests = Proxy<IQuestManager>((_, args) =>
        {
            Assert.Equal(QuestType.GiveCoffee, args[1]);
            Assert.Empty(_client.Packets);
            Assert.Equal((8, 240), (actor.CarryItemId, actor.CarryTimer));
            progressed = true;

            return null;
        });

        new RoomAvatarActionService(TimeProvider.System, quests, null!).GiveHandItem(_room, _client, actor.HabboId);

        Assert.True(progressed);
        Assert.Equal((0, 0, 0), (actor.CarryItemId, actor.CarryTimer, actor.DanceId));
        Assert.Equal([ServerPacketHeader.CarryObjectComposer, ServerPacketHeader.CarryObjectComposer, ServerPacketHeader.HandItemReceivedComposer],
            _client.Packets.Select(packet => packet.Header));
        Assert.Equal([8, 0, 0], _client.Packets.Select(packet => BinaryPrimitives.ReadInt32BigEndian(packet.Body.AsSpan(4))));
    }

    [Fact]
    public void RepeatedHandItemChangesInsideDeliveryShareOneRefreshOnTheNextTick()
    {
        var actor = LegacyRider();
        var calls = 0;
        var depth = 0;
        var maxDepth = 0;
        var changing = true;
        var delivered = new List<int>();
        _client.SendCallback = args =>
        {
            var item = BinaryPrimitives.ReadInt32BigEndian(args.MemoryBuffer.Span[10..]);
            maxDepth = Math.Max(maxDepth, ++depth);

            if (changing && ++calls < 100) {
                actor.CarryItem(item + 1);
            }

            delivered.Add(item);
            depth--;

            return false;
        };

        actor.CarryItem(1);

        Assert.InRange(calls, 1, 6);
        Assert.InRange(maxDepth, 1, 2);
        Assert.NotEqual(actor.CarryItemId, delivered.Last());
        changing = false;
        delivered.Clear();
        actor.Hand.Tick();
        actor.Hand.Tick();

        Assert.Equal(actor.CarryItemId, Assert.Single(delivered));
        Assert.Equal(238, actor.CarryTimer);
    }

    [Theory]
    [InlineData(0, 5)]
    [InlineData(7, 5)]
    [InlineData(7, 7)]
    public void EffectFurniCannotHideAHandItemGivenAfterTheWalkOnSnapshot(int original, int replacement)
    {
        var actor = LegacyRider();
        actor.CarryItem(original);
        var captured = actor.Hand.Snapshot;
        actor.CarryItem(replacement);
        _client.Sent.Clear();

        actor.Hand.HideForEffect(captured);

        Assert.Equal((replacement, 240), (actor.CarryItemId, actor.CarryTimer));
        Assert.Empty(_client.Sent);
    }
}
