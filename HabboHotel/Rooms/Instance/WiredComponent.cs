using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using Plus.Communication.Packets;
using Plus.Communication.Packets.Outgoing.Rooms.Engine;
using Dapper;
using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Plus.Core;
using Plus.Core.Settings;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.Interactor;
using Plus.HabboHotel.Items.Plugins;
using Plus.HabboHotel.Items.Wired;
using Plus.HabboHotel.Items.Wired.Runtime;
using Plus.HabboHotel.Items.Wired.Speech;
using Plus.HabboHotel.Items.Wired.Configuration;
using Plus.HabboHotel.Items.Wired.Variables;
using Plus.HabboHotel.Items.Wired.Modern.Actions;
using Plus.HabboHotel.Items.Wired.Settings;
using Plus.Database;
using Plus.HabboHotel.Rooms.AI;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Groups;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Rooms.Chat.Commands;

namespace Plus.HabboHotel.Rooms.Instance;

public partial class WiredComponent : IWiredRuntimeOperations
{
    private readonly Room _room;
    private readonly WiredStackEngine _engine;
    private readonly WiredTargetResolver _targets;
    private readonly ILogger _logger;
    private readonly TimeProvider _clock;
    internal WiredWorkBudget MoveTowardsWork { get; }
    private readonly IBotManagementStore _botStore;
    private readonly IGameClientManager _clients;
    private readonly IGroupManager _groups;
    private readonly IItemDataManager _definitions;
    private readonly ICommandManager _commands;
    private readonly IAccessControl _access;
    private readonly IItemTravelStore _travelStore;
    private readonly Plus.HabboHotel.Quests.IQuestManager? _quests;
    private readonly Plus.HabboHotel.Quests.IQuestProgressService? _questProgress;
    private readonly Action<WiredModernAction> _bindMovementPublication;

    public WiredComponent(Room instance, ILogger logger, TimeProvider clock, ISettingsManager settings, IWiredRoomSettingsFactory settingsFactory,
        IWiredConfigurationStore configurationStore, IDatabase database, IWiredRewardService rewardService,
        IBotManagementStore botStore, IGameClientManager clients, IGroupManager groups, IItemDataManager definitions,
        ICommandManager commands, IAccessControl access, IItemTravelStore travelStore, Plus.HabboHotel.Quests.IQuestManager? quests = null,
        Plus.HabboHotel.Quests.IQuestProgressService? questProgress = null) //, RoomItem Items)
    {
        _room = instance;
        _counters = new(observeTransition: ObserveClock, gameTransition: ControlGameTimer,
            canBegin: (item, origin, actor) => _highscores?.CanBeginOwned(item, origin, actor) ?? true);
        _logger = logger;
        _clock = clock;
        MoveTowardsWork = new(clock, WiredMoveTowards.WorkCapacity);
        _errors = new(clock);
        _configurationStore = configurationStore;
        _database = database;
        _rewards = rewardService;
        _botStore = botStore;
        _clients = clients;
        _groups = groups;
        _definitions = definitions;
        _commands = commands;
        _access = access;
        _travelStore = travelStore;
        _quests = quests;
        _questProgress = questProgress;
        Settings = settingsFactory.Create(instance);
        _engine = new(
            () => (long)Stopwatch.GetElapsedTime(0).TotalMilliseconds,
            box => ReferenceEquals(_room.GetRoomItemHandler().GetItem(box.Item.Id), box.Item),
            IsActorPresent,
            OnEvent, ExceptionLogger.LogWiredException,
            WiredEngineLimits.FromSettings(settings.TryGetValue),
            CaptureActorVisit);
        _engine.ActionDue = ArmWake;
        _engine.FlashToVisits = (item, visits) => Flash(item, false, visits);
        _targets = new(
            () => _room.GetRoomItemHandler().GetFloor,
            () => _room.GetRoomUserManager().GetUserList(),
            id => _room.GetRoomItemHandler().GetItem(id),
            id => _room.GetRoomUserManager().GetRoomUserByVirtualId(id),
            () => _room.GetRoomItemHandler().GetWallAndFloor);
        _engine.BindRuntime(_room, _targets, this,
            () => _counters.HasRunning || WiredBotTargets.For(_room).HasTargets || _chests?.HasPending == true
                || WiredProjectileFlights.For(_room).HasPending || WiredDeferredStates.For(_room).HasPending
                || VendingDispenses.For(_room).HasPending, PollCounters, FlushExternalChanges);
        _engine.ObserveEvent = (evt, now) =>
        {
            _selectorState.Observe(evt, now);

            if (evt.Kind == WiredEventKind.Leave && evt.Actor != null) {
                ForgetFxActor(evt.Actor);
                WiredAvatarState.For(_room).Forget(evt.Actor);
                WiredBotTargets.For(_room).Forget(evt.Actor);
                WiredGameState.For(_room).Forget(evt.Actor);
            }
        };
        _engine.LeaverSettled = leaver =>
        {
            // A user who already came back keeps the values of the new visit.
            if (_variables?.IsValueCreated == true && _room.GetRoomUserManager()?.GetRoomUserByHabbo(leaver.HabboId) == null) {
                _variables.Value.HolderLeft(WiredVariableRuntimeFrames.UserHolder(leaver));
            }
        };
        // Only these concrete adapters are known silent for publication purposes.
        _engine.PublicationBridgesAreTrusted = true;
        _engine.PublicationEvaluationIsSilent = box => box is Plus.HabboHotel.Items.Wired.Modern.Addons.WiredAddonBox or Plus.HabboHotel.Items.Wired.Modern.Selectors.WiredSelectorBox
            or Plus.HabboHotel.Items.Wired.Modern.Addons.WiredOctoberAddonBox
            or Plus.HabboHotel.Items.Wired.Modern.Conditions.WiredModernCondition
            // This add-on only installs a deferred formatter; the message action performs the reads/output.
            || box is WiredVariableAddonBox { Descriptor.CanonicalName: "wf_xtra_text_output_variable" }
            || box.GetType() == typeof(Plus.HabboHotel.Items.Wired.Modern.Triggers.WiredModernTrigger)
            || box is Plus.HabboHotel.Items.Wired.Modern.Triggers.WiredModernTimedTrigger
            || box is Plus.HabboHotel.Items.Wired.Plugins.WiredPluginCondition or Plus.HabboHotel.Items.Wired.Plugins.WiredPluginTrigger;
        _engine.PublicationObserverIsSilent = evt => evt.Kind != WiredEventKind.Leave;
        // This concrete flush seals from each drained snapshot before publishing its work.
        _engine.PublicationFlushIsSilent = () => true;
        _engine.PublicationPollIsSilent = () => _counterItems.Count == 0 && _chests?.HasPending != true
            && !WiredBotTargets.For(_room).HasTargets;
        _engine.LimitReached = NoteLimit;
        _engine.CinematicSettled = SettleCinematicOffers;
        // The hidden message is echoed as a whisper to its speaker, or to the audience of Set Speech Visibility, after the stack's flash and its messages.
        _engine.SpeechHidden = evt =>
        {
            // The chat service echoes a hidden whisper, because Wired never holds its words.
            if (evt.ChatType == WiredChatType.Whisper || evt.Actor is not { } speaker) {
                return;
            }

            var message = speaker.GetClient()?.GetHabbo() is { } habbo ? RoomUser.RoomFiltered(_room, habbo, evt.Message) : evt.Message;

            foreach (var listener in _speechAudience?.Users ?? [speaker]) {
                if (listener.GetClient() is not { } client || listener != speaker
                    && (client.GetHabbo()?.IgnoresComponent?.IsIgnored(speaker.HabboId) == true || !speaker.IsInEarshotOf(_room, listener))) {
                    continue;
                }

                var echo = new Plus.HabboHotel.Items.Wired.Modern.Actions.WiredChatComposer(speaker.VirtualId, speaker.VirtualId, speaker.ReadBy(listener, message), evt.ChatStyle, -1,
                    true, SpeechIndicator: _speechAudience?.IndicatorColour);
                AfterFlash(() => client.Send(echo));
            }

            if (_speechAudience is { } audience) {
                _room.GetRoomUserManager().TurnHeadsToward(speaker, audience.Hears);
            }
        };
        _engine.PassScope = () => _variables?.IsValueCreated == true ? _variables.Value.OpenPass() : null;
        _engine.CaptureSpeech = (context, trigger) => _variables?.IsValueCreated == true
            ? _variables.Value.CaptureSpeech(context, trigger) : null;
        _engine.ConfigurationPublished = box =>
        {
            UpdateClickEnvironment(box.Item.Id, box);
            ShowRestingState(box);

            if (_variables?.IsValueCreated == true) {
                _variables.Value.ConfigurationSaved(box);
            }

            OctoberConfigurationPublished(box);
        };
        _bindMovementPublication = _engine.CreateMovementPublicationFactory(this, DispatchWalkTransition);
    }

    private int _highscoreClockAdmission;

    private readonly HashSet<long> _wakeDue = [];
    private const long WakeLeadMs = 3;

    /// <summary>Calls the action after the given ms. Tests replace it to see which wake-ups are armed.</summary>
    internal Action<double, Action> WakeAfter { get; set; } = WiredWakeClock.Shared.After;

    /// <summary>The threads that run this room's wake-up passes. Tests give a room its own, so passes of other rooms cannot hold them.</summary>
    internal WiredWakeWorkers Workers { get; set; } = WiredWakeWorkers.Shared;

    /// <summary>Runs a link delivery to another room off the sending room's lock. Tests give a room a thread of its own, so a busy thread pool cannot delay it.</summary>
    internal Action<Action> HandOff { get; set; } = work => _ = Task.Run(work);

    private readonly Dictionary<uint, (long Firing, long At)> _tileChanges = [];

    internal WiredConfigurationStore.IRoomLoad? PrepareRoomLoad(IEnumerable<Item> items, WiredConfigurationStore.IRoomLoad? joined)
    {
        if (ConfigurationStore is not WiredConfigurationStore store) {
            return null;
        }

        if (joined != null) {
            return joined;
        }

        var ids = items.Where(item => item.IsWired && item.Definition.InteractionType != InteractionType.Toner).Select(item => item.Id).ToArray();

        return ids.Length < 2 ? null : new WiredConfigurationStore.RoomLoad(store, ids, error =>
            _logger.LogWarning(error, "Reading Wired configurations individually after a batch failed in room {RoomId}", _room.Id));
    }

    public IWiredItem? LoadWiredBox(Item item) => LoadWiredBox(item, null);

    internal IWiredItem? LoadWiredBox(Item item, WiredConfigurationStore.IRoomLoad? roomLoad)
    {
        if (DescriptorOf(item) is not { } descriptor || CreateConfiguredBox(item, descriptor) is not { } configured) {
            _logger.LogWarning("Unsupported wired type {WiredType} on item {ItemId} in room {RoomId}",
                item.Definition.WiredType, item.Id, _room.Id);

            return null;
        }

        try {
            var saved = roomLoad == null ? ConfigurationStore.Load(item.Id, descriptor) : roomLoad.Load(item.Id, descriptor);

            // A card without a saved row keeps its compiled defaults and gains persistence only on a successful save.
            if (saved != null) {
                if (saved.SelectedItems.Concat(saved.SecondarySelectedItems)
                    .Any(id => _room.GetRoomItemHandler().GetItem(id)?.IsTemporary == true)) {
                    throw new InvalidDataException("Saved static selections cannot reference temporary room furniture.");
                }

                saved = WithRoomPicks(item, descriptor, saved);

                if (!configured.TryValidateConfiguration(saved, out var validated, out var error)) {
                    throw new InvalidDataException(error);
                }

                configured.ApplyConfiguration(validated);
            }

            if (_variables?.IsValueCreated == true) {
                _variables.Value.ConfigurationLoaded(configured);
            }

            return AddBox(configured) ? configured : null;
        }
        catch (Exception error) {
            _logger.LogError(error, "Cannot load Wired configuration for item {ItemId} in room {RoomId}; saved bytes retained: {Reason}",
                item.Id, _room.Id, error.Message);

            return null;
        }
    }

    /// <summary>
    /// A saved card's picks as this room holds them. Furni that left the room drops out of the selection rather than failing the card,
    /// and a pick read from a schema 1 row, which did not record wall picks, takes the wall flag of the furni it names. The saved row
    /// keeps its picks until the card is saved again.
    /// </summary>
    private WiredConfiguration WithRoomPicks(Item item, WiredBoxDescriptor descriptor, WiredConfiguration saved)
    {
        if (saved.Origin?.Native is not { } native) {
            return saved;
        }

        var handler = _room.GetRoomItemHandler();
        ImmutableArray<WiredNativeItemReference> InRoom(ImmutableArray<WiredNativeItemReference> picks) =>
            [.. picks.Select(pick => handler.GetItem(pick.ItemId) is { } furni ? pick with { Wall = furni.IsWallItem } : null).OfType<WiredNativeItemReference>()];
        var primary = InRoom(native.PrimaryItems);
        var secondary = InRoom(native.SecondaryItems);

        if (primary.SequenceEqual(native.PrimaryItems) && secondary.SequenceEqual(native.SecondaryItems)) {
            return saved;
        }

        var placed = native with { PrimaryItems = primary, SecondaryItems = secondary };

        return WiredNativeEditorProjection.TryCompile(item.Id, descriptor, placed, out var runtime, storedRow: true) ? runtime : saved;
    }

    /// <summary>The registry descriptor of placed furniture: named by its definition, or by its legacy wired type.</summary>
    internal static WiredBoxDescriptor? DescriptorOf(Item item) => item.Definition.WiredDescriptor
        ?? (WiredBoxRegistry.TryGetByLegacyType(item.Definition.WiredType, out var descriptor) ? descriptor : null);

    public bool IsTrigger(Item item) => item.Definition.InteractionType == InteractionType.WiredTrigger;

    public bool IsEffect(Item item) => item.Definition.InteractionType == InteractionType.WiredEffect;

    public bool IsCondition(Item item) => item.Definition.InteractionType == InteractionType.WiredCondition;

    public bool OtherBoxHasItem(IWiredItem box, uint itemId)
    {
        if (box == null) {
            return false;
        }

        ICollection<IWiredItem> items = GetEffects(box).Where(x => x.Item.Id != box.Item.Id).ToList();

        if (items != null && items.Count > 0) {
            foreach (var item in items) {
                if (item.Type != WiredBoxType.EffectMoveAndRotate && item.Type != WiredBoxType.EffectMoveFurniFromNearestUser && item.Type != WiredBoxType.EffectMoveFurniToNearestUser) {
                    continue;
                }

                if (item.SetItems == null || item.SetItems.Count == 0) {
                    continue;
                }

                if (item.SetItems.ContainsKey(itemId)) {
                    return true;
                }
            }
        }

        return false;
    }

    public ICollection<IWiredItem> GetTriggers(IWiredItem item) => _engine.GetBoxes(item, InteractionType.WiredTrigger);

    public ICollection<IWiredItem> GetEffects(IWiredItem item) => _engine.GetBoxes(item, InteractionType.WiredEffect);

    public IWiredItem? GetRandomEffect(ICollection<IWiredItem> effects)
    {
        return effects.OrderBy(x => Guid.NewGuid()).FirstOrDefault();
    }

    public ICollection<IWiredItem> GetConditions(IWiredItem item) => _engine.GetBoxes(item, InteractionType.WiredCondition);

    private WiredSpeechAudience? _speechAudience;
    private bool _inSpeech;
    private readonly HashSet<Item> _pendingFlashes = [];
    private readonly WiredDeferredObjectUpdates _objectUpdates = new();

    private readonly Dictionary<Item, int> _flashVisits = [];
    private readonly HashSet<(uint ItemId, object Firing)> _definitionFirings = [];
    private readonly Dictionary<uint, long> _flashWindows = [];

    private readonly List<IServerPacket> _heldMovements = [];
    private int _movementHolds;
    private readonly List<Action> _afterFlash = [];
    private readonly List<Action> _afterEcho = [];

    public bool AddBox(IWiredItem item) => _engine.Mutate(() =>
    {
        if (!_engine.Add(item)) {
            return false;
        }

        UpdateClickEnvironment(item.Item.Id, item);
        CountPluginTrigger(item, 1);

        return true;
    });

    public bool TryRemove(uint itemId) => _engine.Mutate(() =>
    {
        _engine.TryGet(itemId, out var box);

        if (!_engine.Remove(itemId)) {
            return false;
        }

        UpdateClickEnvironment(itemId);
        CountPluginTrigger(box, -1);

        return true;
    });

    public bool TryGet(uint id, [NotNullWhen(true)] out IWiredItem? item) => _engine.TryGet(id, out item);

    public void Cleanup()
    {
        lock (_flashWindows) {
            _flashWindows.Clear();
        }

        WiredTemporaryEffects.For(_room).Clear();
        _engine.Clear();
        ForgetPluginTriggers();
        _selectorState.Reset();
        WiredBotTargets.For(_room).Clear();
        WiredProjectileFlights.For(_room).Clear();
        WiredGameState.For(_room).Clear();
        WiredAvatarState.For(_room).Clear();
        _counters.Clear();
        _counterItems.Clear();
        _clickResponders.Clear();
        _fxViewers.Clear();
        _roomLog.Clear();
        ClearStateWrites();
    }
}
