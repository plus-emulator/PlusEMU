using System.Reflection;
using System.Runtime.CompilerServices;
using Plus.Communication.Packets.Incoming;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.Wired;
using Plus.HabboHotel.Items.Wired.Configuration;
using Plus.HabboHotel.Items.Wired.Runtime;
using Plus.HabboHotel.Items.Wired.Variables;
using Plus.HabboHotel.Quests;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Users;
using Xunit;

namespace Plus.Tests;

public sealed class WiredQuestVariableTests
{
    private static Quest Q(int id, string category, int number, QuestType type, int goal, string name, string? chain = null) =>
        new(id, category, number, type, goal, name, 0, "", 0, null, null, chain ?? category);

    private static readonly Quest[] Table =
    [
        Q(1, "social", 1, QuestType.SocialChat, 5, "chat"),
        Q(2, "social", 2, QuestType.SocialWave, 3, "wave"),
        Q(3, "social", 3, QuestType.ExploreFindItem, 99, "find"),
        Q(4, "solo", 1, QuestType.SocialDance, 2, "dance"),
        Q(5, "dupes", 1, QuestType.SocialChat, 1, "twin"),
        Q(6, "dupes", 2, QuestType.SocialChat, 1, "twin"),
        Q(7, "clash", 1, QuestType.SocialChat, 1, "a"),
        Q(8, "clash", 1, QuestType.SocialChat, 1, "b"),
        Q(9, "campaign_a", 1, QuestType.SocialChat, 1, "split1", "split"),
        Q(10, "campaign_b", 2, QuestType.SocialChat, 1, "split2", "split"),
        Q(11, "campaign", 2, QuestType.SocialChat, 1, "coded2", "code"),
        Q(12, "campaign", 1, QuestType.SocialChat, 1, "coded1", "code")
    ];

    private static Habbo Player(params (int Quest, int Progress)[] progress)
    {
        var habbo = (Habbo)RuntimeHelpers.GetUninitializedObject(typeof(Habbo));
        habbo.Quests = progress.ToDictionary(pair => pair.Quest, pair => pair.Progress);

        return habbo;
    }

    [Fact]
    public void NamesResolveOnlyToOneExactQuestOrChain()
    {
        var quests = new Quests(Table);
        Assert.Equal(1, WiredQuestVariables.ResolveQuest(quests, "chat")!.Id);
        Assert.Null(WiredQuestVariables.ResolveQuest(quests, "Chat")); // exact, case sensitive
        Assert.Null(WiredQuestVariables.ResolveQuest(quests, "twin")); // ambiguous never picks the first
        Assert.Null(WiredQuestVariables.ResolveQuest(quests, "missing"));
        Assert.Equal(new[] { 1, 2, 3 }, WiredQuestVariables.ResolveChain(quests, "social")!.Select(step => step.Id));
        Assert.Null(WiredQuestVariables.ResolveChain(quests, "clash")); // two steps at one position
        Assert.Null(WiredQuestVariables.ResolveChain(quests, "nothing"));
        // A chain is found by its chain code, ordered by number, and must stay inside one campaign.
        Assert.Equal(new[] { 12, 11 }, WiredQuestVariables.ResolveChain(quests, "code")?.Select(step => step.Id));
        Assert.Null(WiredQuestVariables.ResolveChain(quests, "campaign"));
        Assert.Null(WiredQuestVariables.ResolveChain(quests, "split"));
    }

    [Fact]
    public void QuestValueIsTheRealProgressAndChainValueCountsCompletedSteps()
    {
        var quests = new Quests(Table);
        var player = Player((1, 5), (2, 1), (3, 1));
        Assert.Equal(5, WiredQuestVariables.Read(quests, new(WiredQuestKind.Quest, "chat"), player));
        Assert.Null(WiredQuestVariables.Read(quests, new(WiredQuestKind.Quest, "dance"), player)); // not started: not held
        Assert.Equal(0, WiredQuestVariables.Read(quests, new(WiredQuestKind.Quest, "dance"), Player((4, 0)))); // started: held at 0
        Assert.Null(WiredQuestVariables.Read(quests, new(WiredQuestKind.Quest, "twin"), player));
        Assert.Null(WiredQuestVariables.Read(quests, new(WiredQuestKind.Quest, "chat"), null)); // offline or bot
        // Step 1 (5/5) and the find-item step (1 completes it) are done; step 2 is 1/3.
        Assert.Equal(2, WiredQuestVariables.Read(quests, new(WiredQuestKind.Chain, "social"), player));
        Assert.Null(WiredQuestVariables.Read(quests, new(WiredQuestKind.Chain, "clash"), player));
        Assert.Null(WiredQuestVariables.Read(quests, new(WiredQuestKind.Chain, "social"), Player())); // no step started: not held
        Assert.Equal(0, WiredQuestVariables.Read(quests, new(WiredQuestKind.Chain, "social"), Player((2, 1))));
    }

    [Fact]
    public void DerivedKeysUseTheQuestTablesIncludingTheFindItemTarget()
    {
        var quests = new Quests(Table);
        var chat = new WiredQuestBinding(WiredQuestKind.Quest, "chat");
        Assert.Equal([2L, 5, 0, 40, 3], Enumerable.Range(0, 5).Select(sub => WiredQuestVariables.Derive(quests, chat, 2, sub)!.Value));
        Assert.Equal(1, WiredQuestVariables.Derive(quests, chat, 5, 2));
        var find = new WiredQuestBinding(WiredQuestKind.Quest, "find");
        Assert.Equal(1, WiredQuestVariables.Derive(quests, find, 0, 1)); // effective target, not the stored 99
        Assert.Equal(1, WiredQuestVariables.Derive(quests, find, 1, 2));
        var chain = new WiredQuestBinding(WiredQuestKind.Chain, "social");
        // The current step is player-specific, so only the count-based keys derive from the completed count.
        Assert.Equal([3L, 0, 66], Enumerable.Range(1, 3).Select(sub => WiredQuestVariables.Derive(quests, chain, 2, sub)!.Value));
        Assert.Null(WiredQuestVariables.Derive(quests, chain, 2, 0));
        Assert.Equal(1, WiredQuestVariables.Derive(quests, chain, 3, 2));
        Assert.Null(WiredQuestVariables.Derive(quests, new(WiredQuestKind.Quest, "missing"), 1, 0));
    }

    [Fact]
    public void CurrentStepIsTheActualFirstIncompleteStepEvenWhenCompletionIsOutOfOrderOrNumbersHaveGaps()
    {
        var quests = new Quests([Q(11, "gap", 2, QuestType.SocialChat, 1, "g2"), Q(12, "gap", 5, QuestType.SocialChat, 1, "g5"), Q(13, "gap", 9, QuestType.SocialChat, 1, "g9")]);
        var chain = new WiredQuestBinding(WiredQuestKind.Chain, "gap");
        Assert.Equal(2, WiredQuestVariables.CurrentStep(quests, chain, Player()));
        // Steps at numbers 5 and 9 are done, step 2 is not: two complete, yet the current step is 2, not the third position.
        var outOfOrder = Player((12, 1), (13, 1));
        Assert.Equal(2, WiredQuestVariables.Read(quests, chain, outOfOrder));
        Assert.Equal(2, WiredQuestVariables.CurrentStep(quests, chain, outOfOrder));
        Assert.Equal(9, WiredQuestVariables.CurrentStep(quests, chain, Player((11, 1), (12, 1), (13, 1)))); // finished: the last step
        Assert.Null(WiredQuestVariables.CurrentStep(quests, chain, null));
        Assert.Null(WiredQuestVariables.CurrentStep(quests, new(WiredQuestKind.Quest, "g2"), outOfOrder));
        Assert.True(WiredQuestVariables.TryParseKey("@quest.7.current_step", out var id, out var part) && id == 7 && part == "current_step");
        Assert.False(WiredQuestVariables.TryParseKey("@quest.7.other", out _, out _));
    }

    [Fact]
    public void DefinitionIsAWritableUserVariableOverItsOwnTokenAndBlankStaysInactive()
    {
        Assert.True(WiredBoxRegistry.TryGet("wf_var_quest", out var descriptor));
        var blank = WiredNativeEditorProjection.DefaultNative(descriptor);
        Assert.True(WiredNativeEditorProjection.TryCompile(7, descriptor, blank, out var inactive));
        Assert.False(WiredVariableDefinitions.TryDecode("wf_var_quest", 7, 1, 5, inactive, out _, out _));
        Assert.True(WiredNativeEditorProjection.TryCompile(7, descriptor, blank with { Text = "tasks\tchat" }, out var runtime));
        Assert.True(WiredVariableDefinitions.TryDecode("wf_var_quest", 7, 1, 5, runtime, out var definition, out _));
        Assert.Equal(WiredVariableTarget.User, definition!.Target);
        Assert.Equal("tasks", definition.Name);
        Assert.True(definition.HasValue);
        Assert.Equal(new WiredVariableReference(WiredVariableTarget.User, "internal:@quest.7"), definition.Link!.Source);
        Assert.False(definition.Link.ReadOnly); // Give and Change Variable Value reach the quest
        // The builtin token is not a picker id anyone can name directly.
        Assert.False(WiredVariableDescription.TryParseCatalogId("user:internal:@quest.7", out _, out _));
        Assert.True(WiredNativeEditorProjection.TryCompile(7, descriptor, blank with { Text = "tasks only" }, out var malformed));
        Assert.False(WiredVariableDefinitions.TryDecode("wf_var_quest", 7, 1, 5, malformed, out _, out _));
    }

    private const string GameCode = "1795686837869";
    private const string ChainCode = "1795686706974";

    private static readonly Quest[] Event =
    [
        new(2370, "dec26_games", 1, QuestType.CustomWiredAction, 1, GameCode, 1, "", -1, null, null, ChainCode),
        new(2371, "dec26_games", 2, QuestType.CustomWiredAction, 3, "tokens", 1, "", -1, null, null, ChainCode),
        new(5, "social", 1, QuestType.SocialChat, 5, "chat", 0, "", 0, null, null)
    ];

    [Fact]
    public void GiveVariableStartsTheQuestAndTheVariableIsHeldFromThen()
    {
        var stage = new Stage((7, "wf_var_quest", "games\t" + GameCode));
        Assert.Null(stage.Read(7));

        Assert.True(stage.Give(7));
        Assert.Equal(["start 2370"], stage.Quests.Calls);
        Assert.Same(stage.World.Client, stage.Quests.Session);
        Assert.Equal(0, stage.Read(7));

        Assert.False(stage.Give(7, 1)); // already held: a plain Give changes nothing
        Assert.Equal(["start 2370"], stage.Quests.Calls);
        Assert.Equal(0, stage.Read(7));
    }

    [Fact]
    public void GiveWithAValueStartsTheQuestAndThenSetsItsProgress()
    {
        var stage = new Stage((7, "wf_var_quest", "tokens\ttokens"));

        Assert.True(stage.Give(7, 2));
        Assert.Equal(["start 2371", "progress 2371 2"], stage.Quests.Calls);
        Assert.Equal(2, stage.Read(7));
    }

    [Fact]
    public void GiveWithReplaceSetsTheProgressOfAHeldQuest()
    {
        var stage = new Stage((7, "wf_var_quest", "tokens\ttokens"));
        Assert.True(stage.Give(7));

        Assert.True(stage.Give(7, 2, replace: true));
        Assert.Equal(["start 2371", "progress 2371 2"], stage.Quests.Calls);
        Assert.Equal(2, stage.Read(7));
    }

    [Fact]
    public void ChangeVariableValueSetsTheQuestProgressAndTheVariableReadsWhatWasSaved()
    {
        var stage = new Stage((7, "wf_var_quest", "tokens\ttokens"));
        Assert.False(stage.Change(7, 1, 1)); // not held: nothing to change
        Assert.Empty(stage.Quests.Calls);
        Assert.Null(stage.Read(7));

        Assert.True(stage.Give(7));
        Assert.True(stage.Change(7, 1, 1)); // + 1
        Assert.Equal("progress 2371 1", stage.Quests.Calls[^1]);
        Assert.Equal(1, stage.Read(7));

        stage.Change(7, 3, 4); // * 4 asks for 4; the quest manager saves its goal of 3 and completes the quest
        Assert.Equal("progress 2371 4", stage.Quests.Calls[^1]);
        Assert.Equal(3, stage.Read(7));

        stage.Change(7, 2, 1); // the quest is complete and no longer active, so the manager keeps 3
        Assert.Equal("progress 2371 2", stage.Quests.Calls[^1]);
        Assert.Equal(3, stage.Read(7)); // still held and readable after completion
    }

    [Fact]
    public void ChangeOnAQuestThatIsNotAWiredQuestKeepsItsProgress()
    {
        var stage = new Stage((7, "wf_var_quest", "chat\tchat"));
        stage.World.Habbo.Quests[5] = 1;
        Assert.Equal(1, stage.Read(7));

        stage.Change(7, 0, 4);
        Assert.Equal(1, stage.Read(7));
        Assert.Equal(1, stage.World.Habbo.GetQuestProgress(5));
    }

    [Fact]
    public void RemoveVariableLeavesTheQuestAndItsProgress()
    {
        var stage = new Stage((7, "wf_var_quest", "tokens\ttokens"));
        Assert.True(stage.Give(7, 2));
        var calls = stage.Quests.Calls.Count;

        Assert.False(stage.Remove(7));
        Assert.Equal(calls, stage.Quests.Calls.Count);
        Assert.Equal(2, stage.Read(7));
    }

    [Fact]
    public void UnknownOrAmbiguousQuestCodeNeitherReadsNorStarts()
    {
        var stage = new Stage((7, "wf_var_quest", "games\tmissing"));

        Assert.False(stage.Give(7, 1));
        Assert.Empty(stage.Quests.Calls);
        Assert.Null(stage.Read(7));
    }

    [Fact]
    public void GiveChainStartsItsFirstStepAndTheChainValueStaysTheCompletedCount()
    {
        var stage = new Stage((8, "wf_var_quest_chain", "chain\t" + ChainCode));
        var currentStep = new WiredVariableReference(WiredVariableTarget.User, WiredQuestVariables.Token(8, WiredQuestVariables.CurrentStepPart));
        Assert.Null(stage.Read(8));
        Assert.Null(stage.Module.Read(currentStep, stage.Holder, stage.Frame));

        Assert.True(stage.Give(8));
        Assert.Equal(["start 2370"], stage.Quests.Calls);
        Assert.Equal(0, stage.Read(8));
        Assert.Equal(1, stage.Module.Read(currentStep, stage.Holder, stage.Frame)!.Value);

        Assert.False(stage.Give(8)); // held
        Assert.False(stage.Change(8, 0, 2)); // the completed count is read-only
        Assert.Equal(["start 2370"], stage.Quests.Calls);
        Assert.Equal(0, stage.Read(8));

        stage.World.Habbo.Quests[2370] = 1;
        Assert.Equal(1, stage.Read(8));
        Assert.Equal(2, stage.Module.Read(currentStep, stage.Holder, stage.Frame)!.Value);
    }

    // Variable Changed modes: created, value changed, deleted, the increased/decreased/unchanged mask, and any origin.
    private static readonly int[] OnCreated = [1, 0, 0, 0, -1];
    private static readonly int[] OnIncreased = [0, 1, 0, 1, -1];
    private static readonly int[] OnDecreased = [0, 1, 0, 2, -1];

    [Fact]
    public void GiveFiresVariableChangedAsCreatedForTheQuestDefinitionAndItsHolder()
    {
        var stage = new Stage((7, "wf_var_quest", "games\t" + GameCode));

        Assert.True(stage.Give(7));

        var change = Assert.Single(stage.Module.DrainChanges());
        Assert.Equal((WiredVariableChangeKind.Created, stage.Holder.EntityId, stage.Holder.StorageId), (change.Kind, change.EntityId, change.Key.HolderId));
        Assert.Null(change.Before);
        Assert.Equal(0, change.After!.Value);
        Assert.True(stage.Fires(OnCreated, change, 7));
        Assert.False(stage.Fires(OnIncreased, change, 7));

        Assert.False(stage.Give(7)); // already held: nothing changed, nothing fires
        Assert.Empty(stage.Module.DrainChanges());
    }

    [Fact]
    public void ChangeVariableValueFiresVariableChangedWithTheOldAndNewProgress()
    {
        var stage = new Stage((7, "wf_var_quest", "tokens\ttokens"), (9, "wf_var_quest", "games\t" + GameCode));
        Assert.True(stage.Give(7));
        stage.Module.DrainChanges();

        Assert.True(stage.Change(7, 1, 2)); // + 2

        var change = Assert.Single(stage.Module.DrainChanges());
        Assert.Equal((WiredVariableChangeKind.Updated, 0L, 2L, stage.Holder.EntityId), (change.Kind, change.Before!.Value, change.After!.Value, change.EntityId));
        Assert.True(stage.Fires(OnIncreased, change, 7));
        Assert.False(stage.Fires(OnDecreased, change, 7));
        Assert.False(stage.Fires(OnCreated, change, 7));
        Assert.False(stage.Fires(OnIncreased, change, 9)); // another quest variable's trigger
        Assert.True(stage.FiresOnPickedBox(change, 7));
        Assert.False(stage.FiresOnPickedBox(change, 9));

        stage.Change(7, 1, 0); // + 0 changes nothing
        Assert.Empty(stage.Module.DrainChanges());
    }

    [Fact]
    public void GiveWithReplaceOnAHeldQuestFiresAsAProgressChange()
    {
        var stage = new Stage((7, "wf_var_quest", "tokens\ttokens"));
        Assert.True(stage.Give(7));
        stage.Module.DrainChanges();

        Assert.True(stage.Give(7, 2, replace: true));

        var change = Assert.Single(stage.Module.DrainChanges());
        Assert.Equal((WiredVariableChangeKind.Updated, 0L, 2L), (change.Kind, change.Before!.Value, change.After!.Value));
        Assert.True(stage.Fires(OnIncreased, change, 7));

        Assert.False(stage.Give(7, 2, replace: true)); // the same progress again
        Assert.Empty(stage.Module.DrainChanges());
    }

    [Fact]
    public void GiveChainFiresVariableChangedAsCreated()
    {
        var stage = new Stage((8, "wf_var_quest_chain", "chain\t" + ChainCode));

        Assert.True(stage.Give(8));

        var change = Assert.Single(stage.Module.DrainChanges());
        Assert.Equal((WiredVariableChangeKind.Created, 0L), (change.Kind, change.After!.Value));
        Assert.True(stage.Fires(OnCreated, change, 8));
    }

    [Fact]
    public void QuestVariablesListTheRoomUsersWhoHoldThemWithTheirValue()
    {
        var stage = new Stage((7, "wf_var_quest", "tokens\ttokens"), (8, "wf_var_quest_chain", "chain\t" + ChainCode));
        var menu = stage.Menu();
        var quest = menu.Catalog().Find("user:7")!;
        var chain = menu.Catalog().Find("user:8")!;
        Assert.True(quest.HasHolders);
        Assert.True(chain.HasHolders);
        Assert.True(quest.CanCreateAndDelete);
        Assert.True(chain.CanCreateAndDelete);
        Assert.Empty(menu.LiveEntities(quest)); // nobody started the quest
        Assert.Equal(0, menu.Page(quest, 1, 10, 0, -1).Total);

        stage.World.Habbo.Quests[2371] = 2;
        stage.World.Habbo.Quests[2370] = 1;

        Assert.Equal([(stage.Holder.EntityId, 2L)], menu.LiveEntities(quest));
        var page = menu.Page(quest, 1, 10, 0, -1);
        Assert.Equal(2, Assert.Single(page.Holders).Value.Value);
        Assert.Equal([(stage.Holder.EntityId, 1L)], menu.LiveEntities(chain));
    }

    [Fact]
    public void TheCatalogListsQuestVariablesAsInterceptable()
    {
        var stage = new Stage((7, "wf_var_quest", "tokens\ttokens"), (8, "wf_var_quest_chain", "chain\t" + ChainCode));
        stage.Menu();

        Assert.True(stage.World.Room.GetWired().Variables.TryCaptureNativeCatalog(out var catalog));
        Assert.True(catalog!.Variables.Single(variable => variable.Id == "user:7").CanInterceptChanges);
        Assert.True(catalog.Variables.Single(variable => variable.Id == "user:8").CanInterceptChanges);
    }

    [Fact]
    public void TheCatalogLetsGiveAndChangeVariablePickAQuestAndGiveVariablePickAChain()
    {
        var stage = new Stage((7, "wf_var_quest", "tokens\ttokens"), (8, "wf_var_quest_chain", "chain\t" + ChainCode));
        stage.Menu();

        Assert.True(stage.World.Room.GetWired().Variables.TryCaptureNativeCatalog(out var catalog));
        var quest = catalog!.Variables.Single(variable => variable.Id == "user:7");
        var chain = catalog.Variables.Single(variable => variable.Id == "user:8");
        Assert.True(quest.CanCreateAndDelete);
        Assert.True(quest.CanWriteValue);
        Assert.True(chain.CanCreateAndDelete);
        Assert.False(chain.CanWriteValue);
    }

    /// <summary>A room with the quest definitions, driven through the real Give, Change and Remove Variable boxes.</summary>
    private sealed class Stage
    {
        public WiredChestProtocolTests.World World { get; } = new();
        public QuestRuntime Quests { get; } = new(Event);
        public WiredVariableModule Module { get; }
        public WiredVariableHolder Holder { get; }
        public WiredVariableFrame Frame { get; }
        private readonly WiredVariableExecutors _executor;

        private readonly (uint Id, string Box, string Text)[] _definitions;

        public Stage(params (uint Id, string Box, string Text)[] definitions)
        {
            _definitions = definitions;
            var directory = new Directory();
            var bindings = new Dictionary<uint, WiredQuestBinding>();

            foreach (var (id, box, text) in definitions) {
                Assert.True(WiredBoxRegistry.TryGet(box, out var descriptor));
                Assert.True(WiredNativeEditorProjection.TryCompile(id, descriptor, WiredNativeEditorProjection.DefaultNative(descriptor) with { Text = text }, out var runtime));
                Assert.True(WiredVariableDefinitions.TryDecode(box, id, 42, 1, runtime, out var definition, out _));
                directory.Rows[id] = definition!;
                bindings[id] = WiredQuestVariables.Binding(box, text)!;
            }

            Module = new(42, directory, new MemoryWiredVariableStore(), TimeProvider.System,
                new RoomWiredBuiltinVariables(World.Room, quests: Quests, questBindings: bindings.GetValueOrDefault, questProgress: Quests));
            _executor = new(Module, TimeProvider.System);
            Holder = WiredVariableRuntimeFrames.UserHolder(World.Actor);
            Frame = new(42, [Holder]) { Trigger = [Holder] };
            typeof(WiredRoomVariables).GetField("<Module>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(World.Room.GetWired().Variables, Module);
        }

        /// <summary>Places the definition boxes in the room, so its variable menu lists them.</summary>
        public WiredVariableMenu Menu()
        {
            var variables = World.Room.GetWired().Variables;
            typeof(WiredRoomVariables).GetField("_quests", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(variables, Quests);

            foreach (var (id, box, text) in _definitions) {
                Assert.True(WiredBoxRegistry.TryGet(box, out var descriptor));
                var item = new Item { Id = id, RoomId = 42, OwnerId = 1, Definition = new() { Id = id, InteractionName = box } };
                ((System.Collections.Concurrent.ConcurrentDictionary<uint, Item>)typeof(RoomItemHandling)
                    .GetField("_floorItems", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(World.Room.GetRoomItemHandler())!)[id] = item;
                var placed = new WiredVariableDefinitionBox(World.Room, item, descriptor);
                WiredNativeTestSupport.InstallLegacyVariableDraft(placed, new() { Text = text });
                variables.ConfigurationLoaded(placed);
            }

            return new(World.Room, variables);
        }

        /// <summary>Whether a Variable Changed trigger on the definition, with these editor modes, runs for the change.</summary>
        public bool Fires(int[] modes, WiredVariableChange change, uint id)
        {
            Assert.True(WiredBoxRegistry.TryGet("wf_trg_var_changed", out var descriptor));
            var trigger = new WiredVariableChangedTrigger(World.Room, new Item { Id = 500, RoomId = 42 }, descriptor);
            WiredNativeTestSupport.Install(trigger, WiredNativeEditorProjection.DefaultNative(descriptor) with
            {
                OwnedIntParams = [.. modes],
                VariableIds = [$"user:{id}"]
            });

            return trigger.Execute(new WiredRuntimeContext(World.Room, new(WiredEventKind.Variable) { VariableChange = change },
                new(() => [], () => []), new NoOperations()));
        }

        /// <summary>Whether a Variable Changed trigger watching the picked definition box sees the change as a value change.</summary>
        public bool FiresOnPickedBox(WiredVariableChange change, uint id) => WiredVariableChangedTrigger.MatchesPickedBoxes(
            new() { IntParams = [0, 1, 1, 1, 1, 1, 1, -1, 1], SelectedItems = [id] }, change, Module, 42);

        public long? Read(uint id) => Module.Read(new(WiredVariableTarget.User, $"custom:{id}"), Holder, Frame)?.Value;

        public bool Give(uint id, int value = 0, bool replace = false) => Run("wf_act_give_var", [0, replace ? 1 : 0, value, 0, 0], id);

        public bool Change(uint id, int operation, int value) => Run("wf_act_change_var_val", [0, operation, 0, value, 0, 0, 0, 0, 0], id);

        public bool Remove(uint id) => Run("wf_act_remove_var", [0, 0, 0], id);

        private bool Run(string box, int[] parameters, uint id) =>
            _executor.Execute(box, WiredNativeTestSupport.Scalar(box, new() { IntParams = [.. parameters], Text = $"custom:{id}" }), Frame);
    }

    private sealed class NoOperations : IWiredRuntimeOperations
    {
        public bool CallStacks(WiredRuntimeContext context, IEnumerable<Item> targets, bool negative = false) => throw new NotSupportedException();
        public bool SendSignal(WiredRuntimeContext context, IEnumerable<Item> receivers, WiredSelection selection, bool negative = false) => throw new NotSupportedException();
        public void ResetTimers(IEnumerable<Item> targets) => throw new NotSupportedException();
    }

    private sealed class Directory : IWiredVariableDirectory
    {
        public Dictionary<uint, WiredVariableDefinition> Rows { get; } = [];
        public WiredVariableDefinition? Find(uint id) => Rows.GetValueOrDefault(id);
        public uint? GetRoomOwner(uint roomId) => roomId == 42 ? 1u : null;
    }

    /// <summary>Records starts and Wired progress writes, and saves progress only for the active Wired quest up to its goal.</summary>
    private sealed class QuestRuntime(Quest[] table) : IQuestManager, IQuestProgressService
    {
        private int _active;
        public List<string> Calls { get; } = [];
        public GameClient? Session { get; private set; }
        public IReadOnlyList<Quest> GetQuests() => table;
        public Quest? GetQuest(int id) => table.SingleOrDefault(quest => quest.Id == id);
        public void Init() { }
        public int GetAmountOfQuestsInCategory(string category) => table.Count(quest => quest.Category == category);
        public void ProgressUserQuest(GameClient session, QuestType type, int data = 0) => throw new NotSupportedException();
        public Quest? GetNextQuestInSeries(string category, int number) => throw new NotSupportedException();
        public void GetList(GameClient session, ClientPacket? message) => throw new NotSupportedException();
        public void QuestReminder(GameClient session, int questId) => throw new NotSupportedException();
        public void Cancel(GameClient session) => throw new NotSupportedException();
        public void StartNext(GameClient session) => throw new NotSupportedException();

        public void Start(GameClient session, int questId)
        {
            Calls.Add($"start {questId}");
            Session = session;
            session.GetHabbo().Quests.TryAdd(questId, 0);
            _active = questId;
        }

        public void SetWiredProgress(GameClient session, Quest quest, int progress)
        {
            Calls.Add($"progress {quest.Id} {progress}");
            Session = session;

            if (quest.Id != _active || quest.GoalType != QuestType.CustomWiredAction) {
                return;
            }

            var saved = Math.Clamp(progress, 0, quest.GoalData);
            session.GetHabbo().Quests[quest.Id] = saved;

            if (quest.IsCompleted(saved)) {
                _active = 0;
            }
        }
    }

    public sealed class Quests(Quest[] table) : IQuestManager
    {
        public IReadOnlyList<Quest> GetQuests() => table;
        public Quest GetQuest(int id) => table.Single(quest => quest.Id == id);
        public void Init() { }
        public int GetAmountOfQuestsInCategory(string category) => table.Count(quest => quest.Category == category);
        public void ProgressUserQuest(GameClient session, QuestType type, int data = 0) => throw new NotSupportedException();
        public Quest? GetNextQuestInSeries(string category, int number) => throw new NotSupportedException();
        public void GetList(GameClient session, ClientPacket? message) => throw new NotSupportedException();
        public void QuestReminder(GameClient session, int questId) => throw new NotSupportedException();
    }
}
