using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using Plus.Communication.Flash;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.DataFormat;
using Plus.HabboHotel.Users.Inventory.Furniture;
using Plus.HabboHotel.Items.Wired;
using Plus.HabboHotel.Items.Wired.Configuration;
using Plus.HabboHotel.Items.Wired.Modern.Conditions;
using Plus.HabboHotel.Items.Wired.Runtime;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Users;
using Xunit;

namespace Plus.Tests;

public sealed partial class WiredConditionParityTests
{
    [Fact]
    public void CounterTimeKeepsMinuteZeroAndStoresValuesOutsideTheEditorClamped()
    {
        // Minutes above 99 and seconds above 59 are stored as 99 and 59, not refused.
        Assert.True(Validates(0, 0));
        Assert.True(Validates(100, 0));
        Assert.True(Validates(99, 120));
        Assert.Equal((true, false), (Executes(0, 0, 0), Executes(0, 0, 500)));
    }

    [Theory]
    [InlineData(60, 0)]
    [InlineData(99, 119)]
    public void CounterTimeMatchesMinutesSixtyAndNinetyNineAndRejectsOneHalfSecondOff(int minutes, int halves)
    {
        var exact = minutes * 60_000L + halves * 500L;

        Assert.Equal((true, true, false), (Validates(minutes, halves), Executes(minutes, halves, exact), Executes(minutes, halves, exact + 500)));
    }

    [Fact]
    public void NegativeFurniOnAndAvatarOnQuantifiersMatchTheEmptyLabels()
    {
        var mixed = Scene(stackOnFirst: true, stackOnSecond: false, avatarOnFirst: true, avatarOnSecond: false);
        var empty = Scene(stackOnFirst: false, stackOnSecond: false, avatarOnFirst: false, avatarOnSecond: false);
        var occupied = Scene(stackOnFirst: true, stackOnSecond: true, avatarOnFirst: true, avatarOnSecond: true);

        Expect("wf_cnd_has_furni_on", "wf_cnd_furnis_hv_avtrs", mixed, true, false, true, false, "positive mixed");
        Expect("wf_cnd_has_furni_on", "wf_cnd_furnis_hv_avtrs", empty, false, false, false, false, "positive all empty");
        Expect("wf_cnd_has_furni_on", "wf_cnd_furnis_hv_avtrs", occupied, true, true, true, true, "positive all occupied");
        Expect("wf_cnd_not_furni_on", "wf_cnd_not_hv_avtrs", empty, true, true, true, true, "negative all empty");
        Expect("wf_cnd_not_furni_on", "wf_cnd_not_hv_avtrs", occupied, false, false, false, false, "negative all occupied");
        Expect("wf_cnd_not_furni_on", "wf_cnd_not_hv_avtrs", mixed, true, false, false, true, "negative mixed");
    }

    // The box's own option decides on an empty selection as well: 1 is all, 0 is any. The quantifier is stored and has no effect.
    [Theory]
    [InlineData("wf_cnd_furnis_hv_avtrs", false, true)]
    [InlineData("wf_cnd_has_furni_on", false, true)]
    [InlineData("wf_cnd_not_hv_avtrs", true, false)]
    [InlineData("wf_cnd_not_furni_on", false, true)]
    public void AnEmptySelectionFollowsTheOptionAndNotTheQuantifier(string name, bool optionZero, bool optionOne)
    {
        for (var quantifier = 0; quantifier <= 2; quantifier++) {
            Assert.Equal((optionZero, optionOne), (RunEmpty(name, [0], quantifier), RunEmpty(name, [1], quantifier)));
        }
    }

    [Theory]
    [InlineData("wf_cnd_has_altitude", new[] { 0, 0 }, true, false, true)]
    [InlineData("wf_cnd_match_snapshot", new[] { 0, 0, 0, 0 }, true, false, true)]
    [InlineData("wf_cnd_not_match_snap", new[] { 0, 0, 0, 0 }, false, true, false)]
    [InlineData("wf_cnd_stuff_is", new int[0], true, false, true)]
    [InlineData("wf_cnd_not_stuff_is", new int[0], false, true, false)]
    [InlineData("wf_cnd_counter_time_matches", new[] { 0, 0, 0, 0 }, true, false, false)]
    [InlineData("wf_cnd_trggrer_on_frn", new int[0], true, false, false)]
    [InlineData("wf_cnd_not_trggrer_on", new int[0], false, true, true)]
    [InlineData("wf_cnd_actor_dir", new[] { 255 }, true, false, false)]
    [InlineData("wf_cnd_actor_in_group", new int[0], true, false, false)]
    [InlineData("wf_cnd_not_in_group", new int[0], false, true, true)]
    [InlineData("wf_cnd_triggerer_match", new[] { 1 }, true, false, false)]
    public void AnEmptySelectionIsAllAndNeitherAnyNorNotAll(string name, int[] ints, bool all, bool any, bool notAll) =>
        Assert.Equal((all, any, notAll), (RunEmpty(name, ints, 0), RunEmpty(name, ints, 1), RunEmpty(name, ints, 2)));

    private static bool RunEmpty(string name, int[] ints, int quantifier)
    {
        var (room, _, _) = World();
        var box = Box(room, name, _ => null);
        var defaults = WiredNativeEditorProjection.DefaultNative(box.Descriptor);
        var native = defaults with
        {
            OwnedIntParams = [.. ints],
            FurniSourceTypes = [.. defaults.FurniSourceTypes.Select(_ => 200)],
            UserSourceTypes = [.. defaults.UserSourceTypes.Select(_ => 200)],
            Quantifier = quantifier
        };
        Assert.True(WiredNativeEditorProjection.TryCompile(box.Item.Id, box.Descriptor, native, out var proposed));
        Assert.True(box.TryValidateConfiguration(proposed, out var config, out var error), error);
        Assert.Equal(quantifier, config.Origin!.Native.Quantifier);
        box.ApplyConfiguration(config);
        var context = Context(room, [], []);
        context.SelectorKinds = WiredSelectionKind.Furni | WiredSelectionKind.Users;
        context.Selected = new();

        return box.Execute(context);
    }

    [Theory]
    [InlineData(1, 101, "", true)]
    [InlineData(2, 101, "", false)]
    [InlineData(4, 101, "", false)]
    [InlineData(1, 0, "", true)]
    [InlineData(2, 0, "", false)]
    [InlineData(4, 0, "", false)]
    [InlineData(1, 101, "Objecto", true)]
    [InlineData(1, 101, "Missing", false)]
    public void TriggererMatchTreatsAnEmptyNameAsAnyNameAndNegativeIsTheComplement(int kind, int comparison, string text, bool expected)
    {
        Assert.Equal((expected, !expected),
            (TriggererMatches("wf_cnd_triggerer_match", kind, comparison, text), TriggererMatches("wf_cnd_not_triggerer_match", kind, comparison, text)));
    }

    private static bool TriggererMatches(string name, int kind, int comparison, string text)
    {
        var (room, _, _) = World();
        var client = new FlashGameClient(TestGameServer.Instance, new FlashPacketFactory(), TestLogging.GameClient);
        client.SetHabbo(new Habbo { Id = 1, Username = "Objecto", CurrentRoom = room, Client = client });
        var user = new RoomUser(1, 0, 1, room, client, TestChatEmotions.Unused, TestRewardProgress.Unused);
        user.InitializePosition(1, 1, 0);
        var box = Box(room, name, _ => null);
        var native = WiredNativeEditorProjection.DefaultNative(box.Descriptor) with
        {
            OwnedIntParams = [kind],
            UserSourceTypes = [0, comparison],
            Text = text
        };
        Assert.True(WiredNativeEditorProjection.TryCompile(box.Item.Id, box.Descriptor, native, out var proposed));
        Assert.True(box.TryValidateConfiguration(proposed, out var config, out var error), error);
        box.ApplyConfiguration(config);
        var context = Context(room, [], [user]);
        context.Triggering.UserIds.Add(user.VirtualId);

        return box.Execute(context);
    }

    [Theory]
    [InlineData("wf_cnd_not_furni_on", new[] { 1u, 2u }, 0, 1, -1, true, true)]
    [InlineData("wf_cnd_not_furni_on", new[] { 1u }, 0, 1, -1, false, false)]
    [InlineData("wf_cnd_not_furni_on", new[] { 1u, 2u }, 0, 1, 2, false, false)]
    [InlineData("wf_cnd_not_furni_on", new[] { 1u, 2u }, 1, 0, 2, false, false)]
    [InlineData("wf_cnd_has_furni_on", new[] { 1u, 2u }, 0, 1, -1, true, false)]
    public void PickedFurnitureDoesNotCountAsStackedOnOtherPickedFurniture(string name, uint[] picked, int firstZ, int secondZ, int externalZ,
        bool radioZero, bool radioOne)
    {
        Assert.Equal((radioZero, radioOne), (RunStack(name, 0, picked, firstZ, secondZ, externalZ), RunStack(name, 1, picked, firstZ, secondZ, externalZ)));
    }

    private static bool RunStack(string name, int radio, uint[] picked, int firstZ, int secondZ, int externalZ)
    {
        var (room, map, items) = World();
        var first = Floor(1, "subject", 0, 0);
        var second = Floor(2, "subject", 0, 0);
        first.Definition.Height = second.Definition.Height = 1;
        first.SetState(0, 0, firstZ);
        second.SetState(0, 0, secondZ);
        Place(map, items, first);
        Place(map, items, second);

        if (externalZ >= 0) {
            var external = Floor(3, "external", 0, 0);
            external.Definition.Height = 1;
            external.SetState(0, 0, externalZ);
            Place(map, items, external);
        }

        var box = Box(room, name, _ => null);
        var native = WiredNativeEditorProjection.DefaultNative(box.Descriptor) with
        {
            OwnedIntParams = [radio],
            FurniSourceTypes = [100],
            PrimaryItems = [.. picked.Select(id => new WiredNativeItemReference(id, false))]
        };
        Assert.True(WiredNativeEditorProjection.TryCompile(box.Item.Id, box.Descriptor, native, out var proposed));
        Assert.True(box.TryValidateConfiguration(proposed, out var config, out var error), error);
        box.ApplyConfiguration(config);

        return box.Execute(Context(room, items.Values.ToArray(), []));
    }

    private static void Expect(string furniName, string avatarName, Occupancy scene,
        bool furniAny, bool furniAll, bool avatarAny, bool avatarAll, string label)
    {
        var actual = (Run(furniName, 0, scene), Run(furniName, 1, scene), Run(avatarName, 0, scene), Run(avatarName, 1, scene));
        var expected = (furniAny, furniAll, avatarAny, avatarAll);

        Assert.True(actual == expected, $"{label}: expected {expected} actual {actual}");
    }

    private static bool Validates(int minutes, int halves)
    {
        var (room, _, items) = World();
        items[7] = Floor(7, "wf_upcounter1", 0, 0);
        var box = Box(room, "wf_cnd_counter_time_matches", _ => 0);

        return WiredNativeTestSupport.TryValidateRuntime(box, Counter(minutes, halves, 7), out _, out _);
    }

    private static bool Executes(int minutes, int halves, long actual)
    {
        var (room, _, items) = World();
        var counter = Floor(7, "wf_upcounter1", 0, 0);
        items[counter.Id] = counter;
        var box = Box(room, "wf_cnd_counter_time_matches", item => item.Id == counter.Id ? actual : null);
        var proposed = Counter(minutes, halves, counter.Id);

        if (WiredNativeTestSupport.TryValidateRuntime(box, proposed, out var config, out _)) {
            box.ApplyConfiguration(config);
        }
        else {
            box.ApplyConfiguration(proposed);
        }

        var matched = box.Execute(Context(room, [counter], []));
        Assert.Equal(new[] { 1, minutes, halves, 100, 0 }, box.Configuration.IntParams);

        return matched;
    }

    private static bool Run(string name, int radio, Occupancy scene)
    {
        var box = Box(scene.Room, name, _ => null);
        var native = WiredNativeEditorProjection.DefaultNative(box.Descriptor) with
        {
            OwnedIntParams = [radio],
            FurniSourceTypes = [100],
            PrimaryItems = [new(scene.First.Id, false), new(scene.Second.Id, false)]
        };
        Assert.True(WiredNativeEditorProjection.TryCompile(box.Item.Id, box.Descriptor, native, out var proposed));
        Assert.True(box.TryValidateConfiguration(proposed, out var config, out var error), error);
        Assert.Equal(new[] { radio, 100 }, config.IntParams);
        box.ApplyConfiguration(config);
        var matched = box.Execute(Context(scene.Room, scene.Present, scene.Users));
        Assert.Equal(new[] { radio, 100 }, box.Configuration.IntParams);

        return matched;
    }

    private static Occupancy Scene(bool stackOnFirst, bool stackOnSecond, bool avatarOnFirst, bool avatarOnSecond)
    {
        var (room, map, items) = World();
        var first = Floor(1, "subject", 0, 0);
        var second = Floor(2, "subject", 1, 0);
        Place(map, items, first);
        Place(map, items, second);

        if (stackOnFirst) {
            Place(map, items, Floor(11, "stack", 0, 0));
        }

        if (stackOnSecond) {
            Place(map, items, Floor(12, "stack", 1, 0));
        }

        var users = new List<RoomUser>();

        if (avatarOnFirst) {
            users.Add(Avatar(room, 1, 0, 0));
        }

        if (avatarOnSecond) {
            users.Add(Avatar(room, 2, 1, 0));
        }

        if (users.Count == 0) {
            users.Add(Avatar(room, 3, 2, 2));
        }

        return new(room, first, second, items.Values.ToArray(), users.ToArray());
    }

    private static WiredConfiguration Counter(int minutes, int halves, uint counterId) => new()
    {
        IntParams = [1, minutes, halves, 100, 0],
        SelectedItems = [counterId]
    };

    private static WiredModernCondition Box(Room room, string name, Func<Item, long?> counterTime)
    {
        Assert.True(WiredBoxRegistry.TryGet(name, out var descriptor));

        // Native pick validation reads the box item's live room.
        var item = Floor(50, name, 2, 2);
        typeof(Item).GetField("_room", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(item, room);

        return new(room, item, descriptor, TestGroupManager.Empty, counterTime, () => DateTimeOffset.UnixEpoch);
    }

    private static void Place(Gamemap map, ConcurrentDictionary<uint, Item> items, Item item)
    {
        items[item.Id] = item;
        map.AddToMap(item);
    }

    private static RoomUser Avatar(Room room, int id, int x, int y)
    {
        var user = new RoomUser(id, 0, id, room, null, TestChatEmotions.Unused, TestRewardProgress.Unused);
        user.InitializePosition(x, y, 0);

        return user;
    }

    private static Item Floor(uint id, string name, int x, int y)
    {
        var item = new Item
        {
            Id = id,
            ExtraData = new LegacyDataFormat { Data = "0" },
            Definition = new()
            {
                Type = ItemType.Floor,
                ItemName = name,
                InteractionName = name,
                Width = 1,
                Length = 1,
                Modes = 2,
                AdjustableHeights = [],
                VendingIds = [],
                PublicName = name
            }
        };
        item.SetState(x, y, 0);

        return item;
    }

    private static (Room Room, Gamemap Map, ConcurrentDictionary<uint, Item> Items) World()
    {
        var room = (Room)RuntimeHelpers.GetUninitializedObject(typeof(Room));
        typeof(Room).GetField("_interactionClock", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(room, TimeProvider.System);
        var map = new Gamemap(room, new RoomModel("wired-test", 0, 0, 0, 0, "000\r000\r000", 0, 0, true),
            TestLogging.Navigation, TestRoomSettings.Empty, TestGroupManager.Empty, TestNavigationDatabase.Instance, TestNavigationRewards.Instance);
        var handler = new RoomItemHandling(room, TestRoomItemStore.Instance, TestRoomItemMetadataStore.Instance,
            TestGameClientManager.Empty, TestLanguageManager.RoomItems, TestItemRuntime.Interactors, TestItemRuntime.Travel, TestItemRuntime.Rewards);
        typeof(Room).GetField("_gamemap", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(room, map);
        typeof(Room).GetField("_roomItemHandling", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(room, handler);
        typeof(Room).GetField("_roomUserManager", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(room,
            new RoomUserManager(room, TestRoomUserStore.Instance, TimeProvider.System, new TestRewardProgress(),
                TestChatEmotions.Unused, TestBotAiFactory.Inert, TestGameClientManager.Empty, TestItemRuntime.Travel, TestItemRuntime.Settings));
        TestRoomUserSnapshots.Install(room);
        typeof(Gamemap).GetProperty("GameMap")!.SetValue(map, new byte[map.Model.MapSizeX, map.Model.MapSizeY]);
        typeof(Gamemap).GetProperty("EffectMap")!.SetValue(map, new byte[map.Model.MapSizeX, map.Model.MapSizeY]);

        return (room, map, (ConcurrentDictionary<uint, Item>)typeof(RoomItemHandling).GetField("_floorItems", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(handler)!);
    }

    private static WiredRuntimeContext Context(Room room, Item[] items, RoomUser[] users) =>
        new(room, new(WiredEventKind.Use), new(() => items, () => users), new UnusedOperations());

    private sealed record Occupancy(Room Room, Item First, Item Second, Item[] Present, RoomUser[] Users);

    private sealed class UnusedOperations : IWiredRuntimeOperations
    {
        public bool CallStacks(WiredRuntimeContext context, IEnumerable<Item> targets, bool negative = false) => throw new NotSupportedException();
        public bool SendSignal(WiredRuntimeContext context, IEnumerable<Item> receivers, WiredSelection selection, bool negative = false) => throw new NotSupportedException();
        public void ResetTimers(IEnumerable<Item> targets) => throw new NotSupportedException();
    }
}
