using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.DataFormat;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Users.Inventory.Furniture;

namespace Plus.Tests;

/// <summary>A loaded room with the item and user managers only, for services that look things up in a room.</summary>
internal static class TestRoomWithFurni
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

    internal static Room Create(uint id, int ownerId = 0)
    {
        var room = (Room)RuntimeHelpers.GetUninitializedObject(typeof(Room));
        room.Id = id;
        room.OwnerId = ownerId;
        Set(room, "_roomItemHandling", new RoomItemHandling(room, TestRoomItemStore.Instance, TestRoomItemMetadataStore.Instance, TestGameClientManager.Empty,
            TestLanguageManager.RoomItems, TestItemRuntime.Interactors, TestItemRuntime.Travel, TestItemRuntime.Rewards));
        Set(room, "_roomUserManager", new RoomUserManager(room, TestRoomUserStore.Instance, TimeProvider.System, new TestRewardProgress(), TestChatEmotions.Unused,
            TestBotAiFactory.Inert, TestGameClientManager.Empty, TestItemRuntime.Travel, TestItemRuntime.Settings));

        return room;
    }

    internal static Item Place(Room room, uint id, uint ownerId, InteractionType interaction, ItemType type = ItemType.Floor, uint definitionId = 1, string name = "")
    {
        var item = new Item
        {
            Id = id,
            RoomId = room.Id,
            OwnerId = ownerId,
            Definition = new() { Id = definitionId, ItemName = name, Type = type, InteractionType = interaction },
            ExtraData = new LegacyDataFormat()
        };
        typeof(Item).GetField("_room", Hidden)!.SetValue(item, room);
        Field<ConcurrentDictionary<uint, Item>>(room.GetRoomItemHandler(), type == ItemType.Floor ? "_floorItems" : "_wallItems")[id] = item;

        return item;
    }

    internal static RoomUser Enter(Room room, GameClient client)
    {
        var id = client.GetHabbo().Id;
        var user = new RoomUser(id, room.Id, id, room, client, TestChatEmotions.Unused, TestRewardProgress.Unused) { InternalRoomId = id };
        Field<ConcurrentDictionary<int, RoomUser>>(room.GetRoomUserManager(), "_users")[id] = user;
        client.GetHabbo().CurrentRoom = room;

        return user;
    }

    private static T Field<T>(object owner, string name) => (T)owner.GetType().GetField(name, Hidden)!.GetValue(owner)!;
    private static void Set(Room room, string name, object value) => typeof(Room).GetField(name, Hidden)!.SetValue(room, value);
}
