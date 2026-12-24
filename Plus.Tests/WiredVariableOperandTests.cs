using System.Runtime.CompilerServices;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.Wired.Configuration;
using Plus.HabboHotel.Items.Wired.Runtime;
using Plus.HabboHotel.Items.Wired.Variables;
using Plus.HabboHotel.Rooms;
using Xunit;

namespace Plus.Tests;

public sealed class WiredVariableOperandTests
{
    [Theory]
    [InlineData(WiredVariableTarget.User)]
    [InlineData(WiredVariableTarget.Furni)]
    public void TypedExecutorAssignsAndComparesTheFirstReadableReference(WiredVariableTarget target)
    {
        var room = (Room)RuntimeHelpers.GetUninitializedObject(typeof(Room));
        room.Id = 1;
        room.OwnerId = 5;
        var items = new[] { new Item { Id = 301, OwnerId = 5 }, new Item { Id = 302, OwnerId = 5 } };
        var users = new[] { new RoomUser(901, 1, 1, room, null, TestChatEmotions.Unused, TestRewardProgress.Unused), new RoomUser(902, 1, 2, room, null, TestChatEmotions.Unused, TestRewardProgress.Unused) };
        var context = new WiredRuntimeContext(room, new(WiredEventKind.Enter), new(() => items, () => users), new UnusedOperations());
        context.SelectorPool.FurniIds.UnionWith(items.Select(x => x.Id));
        context.SelectorPool.UserIds.UnionWith(users.Select(x => x.VirtualId));
        var frame = WiredVariableRuntimeFrames.Create(context);
        var holders = frame.Holders.Where(x => x.Target == target).ToArray();
        var directory = new Directory(target, target);
        var module = new WiredVariableModule(1, directory, new MemoryWiredVariableStore(), new FixedTimeProvider(DateTimeOffset.FromUnixTimeMilliseconds(1000)));

        for (var i = 0; i < holders.Length; i++) {
            module.Mutate(new(target, "custom:10"), holders[i], WiredVariableMutation.Give, 0, frame);

            // Furni destinations take the value of a different furni reference holder each, so here only the first furni holds
            // the reference and every destination reads its value.
            if (target == WiredVariableTarget.User || i == 0) {
                module.Mutate(new(target, "custom:11"), holders[i], WiredVariableMutation.Give, (i + 1) * 10, frame);
            }
        }

        var box = Assert.IsType<WiredVariableConfiguredBox>(WiredVariableBoxFactory.Create(room,
            new Item { Id = 50, Definition = new() { InteractionName = "wf_act_change_var_val" } }, module, new FixedTimeProvider(DateTimeOffset.FromUnixTimeMilliseconds(2000))));
        var configuration = Config(target, target);
        var air = WiredNativeAuxiliaryEditor.AirTarget((int)target);
        var prefix = target == WiredVariableTarget.User ? "user:" : "furni:";
        WiredNativeTestSupport.Install(box, WiredNativeEditorProjection.DefaultNative(box.Descriptor) with
        {
            OwnedIntParams = [air, 0, 1, 0, 0, air],
            UserSourceTypes = [200, 200],
            FurniSourceTypes = [200, 200],
            VariableIds = [prefix + "10", prefix + "11"]
        });
        Assert.True(box.Execute(context));
        Assert.Equal(new long[] { 10, 10 }, holders.Select(x => module.Read(new(target, "custom:10"), x, frame)!.Value));
        var executor = new WiredVariableExecutors(module, new FixedTimeProvider(DateTimeOffset.FromUnixTimeMilliseconds(2000)));
        Assert.True(executor.Execute("wf_cnd_var_val_match", WiredNativeTestSupport.Scalar("wf_cnd_var_val_match", configuration with { IntParams = [(int)target, 2, 1, 0, (int)target, 200, 200, 200, 200, 0] }), frame));
        Assert.True(executor.Execute("wf_cnd_var_val_match", WiredNativeTestSupport.Scalar("wf_cnd_var_val_match", configuration with { Text = "custom:10\tcustom:10\t", IntParams = [(int)target, 2, 1, 0, (int)target, 200, 200, 200, 200, 0] }), frame));
        Assert.False(executor.Execute("wf_act_change_var_val", WiredNativeTestSupport.Scalar("wf_act_change_var_val", configuration with { Text = "custom:10\tcustom:99\t" }), frame));
        module.DrainChanges();
        Assert.False(executor.Execute("wf_act_change_var_val", WiredNativeTestSupport.Scalar("wf_act_change_var_val", configuration with { Text = "custom:12\tcustom:11\t", IntParams = [(int)target, 1, 1, 0, (int)target, 200, 200, 200, 200] }), frame));
        Assert.Empty(module.DrainChanges());
        var reversed = new WiredVariableFrame(1, frame.Holders) { Signal = holders.Reverse().ToArray() };
        reversed.Selector.AddRange(holders);

        foreach (var holder in holders) {
            module.Mutate(new(target, "custom:10"), holder, WiredVariableMutation.Set, 0, reversed);
        }

        Assert.True(executor.Execute("wf_act_change_var_val", WiredNativeTestSupport.Scalar("wf_act_change_var_val", configuration with { IntParams = [(int)target, 0, 1, 0, (int)target, 200, 200, 201, 201] }), reversed));
        Assert.Equal(target == WiredVariableTarget.Furni ? new long[] { 10, 10 } : [20, 20], holders.Select(x => module.Read(new(target, "custom:10"), x, reversed)!.Value));
    }

    [Fact]
    public void DifferentTargetReferencesUseTheFirstReadableValueForEveryDestination()
    {
        var users = Enumerable.Range(1, 3).Select(i => new WiredVariableHolder(WiredVariableTarget.User, 900 + i, i)).ToArray();
        var furniture = new[] { new WiredVariableHolder(WiredVariableTarget.Furni, 301, 301), new WiredVariableHolder(WiredVariableTarget.Furni, 302, 302) };
        var frame = new WiredVariableFrame(1, users.Concat(furniture).ToArray());
        frame.Selector.AddRange(frame.Holders);
        var module = new WiredVariableModule(1, new Directory(WiredVariableTarget.User, WiredVariableTarget.Furni), new MemoryWiredVariableStore(), new FixedTimeProvider(DateTimeOffset.FromUnixTimeMilliseconds(1000)));

        foreach (var user in users) {
            module.Mutate(new(user.Target, "custom:10"), user, WiredVariableMutation.Give, 0, frame);
        }

        for (var i = 0; i < furniture.Length; i++) {
            module.Mutate(new(furniture[i].Target, "custom:11"), furniture[i], WiredVariableMutation.Give, (i + 1) * 10, frame);
        }

        var executor = new WiredVariableExecutors(module, new FixedTimeProvider(DateTimeOffset.FromUnixTimeMilliseconds(2000)));
        Assert.True(executor.Execute("wf_act_change_var_val", WiredNativeTestSupport.Scalar("wf_act_change_var_val", Config(WiredVariableTarget.User, WiredVariableTarget.Furni)), frame));
        Assert.Equal(new long[] { 10, 10, 10 }, users.Select(x => module.Read(new(x.Target, "custom:10"), x, frame)!.Value));
    }

    [Theory]
    [InlineData(0, 0, true, false, false)]
    [InlineData(2, 0, false, false, true)]
    [InlineData(2, 1, false, true, true)]
    [InlineData(2, 2, true, true, false)]
    public void NotHasVariableIsTheOppositeOfHasVariableForEveryQuantifier(int count, int present, bool all, bool any, bool notAll)
    {
        var holders = Enumerable.Range(1, count).Select(i => new WiredVariableHolder(WiredVariableTarget.User, 900 + i, i)).ToArray();
        var frame = new WiredVariableFrame(1, holders);
        frame.Selector.AddRange(holders);
        var module = new WiredVariableModule(1, new Directory(WiredVariableTarget.User, WiredVariableTarget.User), new MemoryWiredVariableStore(), new FixedTimeProvider(DateTimeOffset.FromUnixTimeMilliseconds(1000)));

        foreach (var holder in holders.Take(present)) {
            module.Mutate(new(holder.Target, "custom:10"), holder, WiredVariableMutation.Give, 1, frame);
        }

        var executor = new WiredVariableExecutors(module, new FixedTimeProvider(DateTimeOffset.FromUnixTimeMilliseconds(2000)));
        bool Run(string name, int quantifier) => executor.Execute(name,
            WiredNativeTestSupport.Scalar(name, new() { IntParams = [0, 200, 0, quantifier], Text = "custom:10" }), frame);

        Assert.Equal((all, any, notAll), (Run("wf_cnd_has_var", 0), Run("wf_cnd_has_var", 1), Run("wf_cnd_has_var", 2)));
        Assert.Equal((!all, !any, !notAll), (Run("wf_cnd_neg_has_var", 0), Run("wf_cnd_neg_has_var", 1), Run("wf_cnd_neg_has_var", 2)));
    }

    // The operand comes from a variable that nobody holds.
    [Theory]
    [InlineData(0, 0, true, true, true)]
    [InlineData(0, 1, true, false, false)]
    [InlineData(0, 2, true, false, false)]
    [InlineData(2, 0, false, false, false)]
    [InlineData(2, 1, false, false, false)]
    [InlineData(2, 2, false, true, true)]
    public void AMissingOperandFollowsTheRuleOfItsCondition(int count, int quantifier, bool value, bool sameHolder, bool age)
    {
        var holders = Enumerable.Range(1, count).Select(i => new WiredVariableHolder(WiredVariableTarget.User, 900 + i, i)).ToArray();
        var frame = new WiredVariableFrame(1, holders);
        frame.Selector.AddRange(holders);
        var module = new WiredVariableModule(1, new Directory(WiredVariableTarget.User, WiredVariableTarget.User), new MemoryWiredVariableStore(), TimeProvider.System);

        foreach (var holder in holders) {
            module.Mutate(new(holder.Target, "custom:10"), holder, WiredVariableMutation.Give, 1, frame);
        }

        var executor = new WiredVariableExecutors(module, TimeProvider.System);
        bool Run(string name, params int[] ints) => executor.Execute(name, WiredNativeTestSupport.Scalar(name, new() { IntParams = [.. ints], Text = "custom:10\tcustom:11" }), frame);

        Assert.Equal(value, Run("wf_cnd_var_val_match", 0, 1, 1, 0, 0, 200, 200, 200, 200, 0, quantifier));
        Assert.Equal(sameHolder, Run("wf_cnd_var_val_match", 0, 1, 1, 0, 0, 200, 200, 200, 200, 1, quantifier));
        Assert.Equal(age, executor.Execute("wf_cnd_var_age_match",
            new() { IntParams = [0, 0, 0, 1000, 0, 200, 200, 1, 0, 200, 200, quantifier], VariableIds = ["user:10", "user:11"] }, frame));
    }

    [Fact]
    public void AgeConditionUsesOneUtcSampleAndHandlesExactFutureAndMissingTimes()
    {
        var holder = new WiredVariableHolder(WiredVariableTarget.User, 900, 1);
        var frame = new WiredVariableFrame(1, [holder]);
        frame.Selector.Add(holder);
        var store = new MemoryWiredVariableStore();
        store.Mutate(new(10, holder.Target, holder.StableId), _ => new(1, DateTimeOffset.FromUnixTimeMilliseconds(1000), null));
        var module = new WiredVariableModule(1, new AgeDirectory(), store,
            new FixedTimeProvider(DateTimeOffset.FromUnixTimeMilliseconds(1000)));
        var clock = new CountingClock(DateTimeOffset.FromUnixTimeMilliseconds(2000));
        var executor = new WiredVariableExecutors(module, clock);
        var lessThan = new WiredConfiguration { IntParams = [0, 0, 0, 1000, 0, 200, 200, 0], Text = "custom:10" };
        Assert.False(executor.Execute("wf_cnd_var_age_match", WiredNativeTestSupport.Scalar("wf_cnd_var_age_match", lessThan), frame));
        Assert.Equal(1, clock.Reads);
        store.Mutate(new(10, holder.Target, holder.StableId), _ => new(1,
            DateTimeOffset.FromUnixTimeMilliseconds(1000).AddTicks(1), null));
        Assert.True(executor.Execute("wf_cnd_var_age_match", WiredNativeTestSupport.Scalar("wf_cnd_var_age_match", lessThan), frame));
        var greaterThan = lessThan with { IntParams = [0, 0, 2, 999, 0, 200, 200, 0] };
        Assert.True(executor.Execute("wf_cnd_var_age_match", WiredNativeTestSupport.Scalar("wf_cnd_var_age_match", greaterThan), frame));
        store.Mutate(new(10, holder.Target, holder.StableId), _ => new(1, clock.Now.AddSeconds(1), null));
        Assert.True(executor.Execute("wf_cnd_var_age_match", WiredNativeTestSupport.Scalar("wf_cnd_var_age_match", lessThan), frame));
        store.Mutate(new(10, holder.Target, holder.StableId), _ => new(1, null, null));
        Assert.False(executor.Execute("wf_cnd_var_age_match", WiredNativeTestSupport.Scalar("wf_cnd_var_age_match", lessThan), frame));
    }

    [Fact]
    public void AgeConditionComparesLongDurationsAtExactTickBoundariesWithoutOverflow()
    {
        var holder = new WiredVariableHolder(WiredVariableTarget.User, 900, 1);
        var frame = new WiredVariableFrame(1, [holder]);
        frame.Selector.Add(holder);
        var store = new MemoryWiredVariableStore();
        var now = new DateTimeOffset(2200, 1, 1, 0, 0, 0, TimeSpan.Zero);
        const long hundredYearsInTicks = 100L * 31536000000 * TimeSpan.TicksPerMillisecond;
        var module = new WiredVariableModule(1, new AgeDirectory(), store, new FixedTimeProvider(now));
        var clock = new CountingClock(now);
        var executor = new WiredVariableExecutors(module, clock);
        var less = new WiredConfiguration { IntParams = [0, 0, 0, 100, 7, 200, 200, 0], Text = "custom:10" };
        var greater = less with { IntParams = [0, 0, 2, 100, 7, 200, 200, 0] };

        store.Mutate(new(10, holder.Target, holder.StableId), _ => new(1, now.AddTicks(-hundredYearsInTicks), null));
        Assert.False(executor.Execute("wf_cnd_var_age_match", WiredNativeTestSupport.Scalar("wf_cnd_var_age_match", less), frame));
        Assert.False(executor.Execute("wf_cnd_var_age_match", WiredNativeTestSupport.Scalar("wf_cnd_var_age_match", greater), frame));
        store.Mutate(new(10, holder.Target, holder.StableId), _ => new(1, now.AddTicks(-hundredYearsInTicks + 1), null));
        Assert.True(executor.Execute("wf_cnd_var_age_match", WiredNativeTestSupport.Scalar("wf_cnd_var_age_match", less), frame));
        store.Mutate(new(10, holder.Target, holder.StableId), _ => new(1, now.AddTicks(-hundredYearsInTicks - 1), null));
        Assert.True(executor.Execute("wf_cnd_var_age_match", WiredNativeTestSupport.Scalar("wf_cnd_var_age_match", greater), frame));

        var huge = less with { IntParams = [0, 0, 0, 1000000, 7, 200, 200, 0] };
        Assert.True(executor.Execute("wf_cnd_var_age_match", WiredNativeTestSupport.Scalar("wf_cnd_var_age_match", huge), frame));
        var maximum = less with { IntParams = [0, 0, 0, int.MaxValue, 7, 200, 200, 0] };
        Assert.True(executor.Execute("wf_cnd_var_age_match", WiredNativeTestSupport.Scalar("wf_cnd_var_age_match", maximum), frame));
        Assert.Equal(6, clock.Reads);
    }

    [Theory]
    [InlineData(0, true, false, false)]
    [InlineData(1, false, true, false)]
    [InlineData(2, false, false, true)]
    [InlineData(3, true, true, false)]
    [InlineData(4, true, false, true)]
    [InlineData(5, false, true, true)]
    public void AgeConditionHasTheSixComparisons(int comparison, bool younger, bool same, bool older)
    {
        var holder = new WiredVariableHolder(WiredVariableTarget.User, 900, 1);
        var frame = new WiredVariableFrame(1, [holder]);
        frame.Selector.Add(holder);
        var store = new MemoryWiredVariableStore();
        var now = new DateTimeOffset(2200, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var executor = new WiredVariableExecutors(new(1, new AgeDirectory(), store, new FixedTimeProvider(now)), new CountingClock(now));
        var box = new WiredConfiguration { IntParams = [0, 0, comparison, 1, 1, 200, 200, 0], Text = "custom:10" };

        foreach (var (age, expected) in new[] { (999, younger), (1000, same), (1001, older) }) {
            store.Mutate(new(10, holder.Target, holder.StableId), _ => new(1, now.AddMilliseconds(-age), null));
            Assert.Equal(expected, executor.Execute("wf_cnd_var_age_match", WiredNativeTestSupport.Scalar("wf_cnd_var_age_match", box), frame));
        }
    }

    [Theory]
    [InlineData(1, 0, true)]
    [InlineData(-2, -1, false)]
    public void AgeConditionReadsADurationOfSixtyFourBits(int high, int low, bool younger)
    {
        var holder = new WiredVariableHolder(WiredVariableTarget.User, 900, 1);
        var frame = new WiredVariableFrame(1, [holder]);
        frame.Selector.Add(holder);
        var store = new MemoryWiredVariableStore();
        var now = new DateTimeOffset(2200, 1, 1, 0, 0, 0, TimeSpan.Zero);
        store.Mutate(new(10, holder.Target, holder.StableId), _ => new(1, now.AddSeconds(-1), null));
        var executor = new WiredVariableExecutors(new(1, new AgeDirectory(), store, new FixedTimeProvider(now)), new CountingClock(now));

        Assert.Equal(younger, executor.Execute("wf_cnd_var_age_match",
            new() { IntParams = [0, 0, 0, low, 7, 200, 200, 0, 0, 0, 1, high], VariableIds = ["user:10", "0"] }, frame));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void AValueMatchWithoutItsReferenceVariableNeverPasses(int holders)
    {
        var holder = new WiredVariableHolder(WiredVariableTarget.User, 900, 1);
        var frame = new WiredVariableFrame(1, [holder]);
        frame.Selector.AddRange(Enumerable.Repeat(holder, holders));
        var module = new WiredVariableModule(1, new Directory(WiredVariableTarget.User, WiredVariableTarget.User), new MemoryWiredVariableStore(), TimeProvider.System);
        module.Mutate(new(holder.Target, "custom:10"), holder, WiredVariableMutation.Give, 1, frame);

        foreach (var quantifier in new[] { 0, 1, 2 }) {
            Assert.False(new WiredVariableExecutors(module, TimeProvider.System).Execute("wf_cnd_var_val_match",
                new() { IntParams = [0, 1, 1, 0, 0, 200, 200, 200, 200, 0, quantifier], VariableIds = ["user:10", "0"] }, frame));
        }
    }

    [Fact]
    public void TimestampSortingExcludesUnknownAndPreservesPoolOrderForTies()
    {
        var holders = Enumerable.Range(1, 4)
            .Select(i => new WiredVariableHolder(WiredVariableTarget.User, i, 900 + i))
            .Append(new(WiredVariableTarget.User, 5, 800)).ToArray();
        var frame = new WiredVariableFrame(1, holders);
        var store = new MemoryWiredVariableStore();
        store.Mutate(new(10, WiredVariableTarget.User, 1), _ => new(1, null, null));
        store.Mutate(new(10, WiredVariableTarget.User, 2), _ => new(1, DateTimeOffset.FromUnixTimeMilliseconds(100).AddTicks(9), null));
        store.Mutate(new(10, WiredVariableTarget.User, 3), _ => new(1, DateTimeOffset.FromUnixTimeMilliseconds(100).AddTicks(1), null));
        store.Mutate(new(10, WiredVariableTarget.User, 4), _ => new(1, DateTimeOffset.FromUnixTimeMilliseconds(200), null));
        store.Mutate(new(10, WiredVariableTarget.User, 5), _ => new(1, DateTimeOffset.FromUnixTimeMilliseconds(200), null));
        var module = new WiredVariableModule(1, new AgeDirectory(), store,
            new FixedTimeProvider(DateTimeOffset.UnixEpoch));

        Assert.Equal(new long[] { 3, 2, 4, 5 }, WiredVariablePredicates.Filter(module,
            new(WiredVariableTarget.User, "custom:10"), holders, frame, 2, 5).Select(x => x.StableId));
        Assert.Equal(new long[] { 4, 5, 2, 3 }, WiredVariablePredicates.Filter(module,
            new(WiredVariableTarget.User, "custom:10"), holders, frame, 3, 5).Select(x => x.StableId));
    }
    private static WiredConfiguration Config(WiredVariableTarget target, WiredVariableTarget reference) => new()
    { IntParams = [(int)target, 0, 1, 0, (int)reference, 200, 200, 200, 200], Text = "custom:10\tcustom:11\t" };
    private sealed class Directory(WiredVariableTarget target, WiredVariableTarget reference) : IWiredVariableDirectory
    {
        public WiredVariableDefinition? Find(uint id) => id is >= 10 and <= 12 ? new(id, 1, 5, $"v{id}", id == 11 ? reference : target, WiredVariableAvailability.RoomActive, true,
            Link: id == 12 ? new(1, new(target, "custom:10"), true) : null) : null;
        public uint? GetRoomOwner(uint roomId) => roomId == 1 ? 5u : null;
    }
    private sealed class AgeDirectory : IWiredVariableDirectory
    {
        public WiredVariableDefinition? Find(uint id) => id == 10
            ? new(id, 1, 5, "age", WiredVariableTarget.User, WiredVariableAvailability.Persistent, true) : null;
        public uint? GetRoomOwner(uint roomId) => roomId == 1 ? 5u : null;
    }
    private sealed class CountingClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; } = now;
        public int Reads { get; private set; }
        public override DateTimeOffset GetUtcNow()
        {
            Reads++;

            return Now;
        }
    }
    private sealed class UnusedOperations : IWiredRuntimeOperations
    {
        public bool CallStacks(WiredRuntimeContext context, IEnumerable<Item> targets, bool negative = false) => throw new NotSupportedException();
        public bool SendSignal(WiredRuntimeContext context, IEnumerable<Item> receivers, WiredSelection selection, bool negative = false) => throw new NotSupportedException();
        public void ResetTimers(IEnumerable<Item> targets) => throw new NotSupportedException();
    }
}
