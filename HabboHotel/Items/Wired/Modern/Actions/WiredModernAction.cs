using System.Globalization;
using Microsoft.Extensions.Logging;
using Plus.Communication.Packets.Outgoing.Rooms.Furni.Wired;
using Plus.HabboHotel.Items.Wired.Configuration;
using Plus.HabboHotel.Items.Wired.Runtime;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.AI;
using Plus.HabboHotel.GameClients;

namespace Plus.HabboHotel.Items.Wired.Modern.Actions;

public sealed partial class WiredModernAction : WiredModernBox, IWiredContextualAction
{
    /// <summary>The whisper a Kick User sends the room owner it cannot kick.</summary>
    internal const string KickOwnerException = "Wired kick exception: Room owner";
    private readonly WiredCounterController _clocks;
    private readonly Action<WiredRuntimeEvent> _publish;
    private Action<WiredRuntimeEvent>? _headingPublisher;
    private Func<WiredRuntimeContext, WiredRuntimeEvent, bool?>? _headingCollision;
    private readonly WiredRoomMovement _movement;
    private readonly WiredRoomLog _roomLog;
    private readonly WiredDirectionalActions _directions = new();
    private readonly ILogger _logger;
    private readonly TimeProvider _clock;
    private readonly Random? _random;
    private readonly IWiredRewardService _rewards;
    private readonly IBotManagementStore _botStore;
    private readonly IGameClientManager _clients;
    private readonly IItemDataManager _definitions;
    private readonly IItemTravelStore _travelStore;
    public static readonly IReadOnlySet<string> OtherNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "wf_act_control_clock", "wf_act_adjust_clock", "wf_act_reset_timers", "wf_act_call_stacks", "wf_act_neg_call_stacks",
        "wf_act_send_signal", "wf_act_neg_send_signal", "wf_act_log", "wf_act_neg_log", "wf_act_show_message", "wf_act_click_conf",
        "wf_act_chase", "wf_act_flee", "wf_act_move_to_dir", "wf_act_move_rotate_user", "wf_act_freeze", "wf_act_unfreeze",
        "wf_act_join_team", "wf_act_leave_team", "wf_act_give_score", "wf_act_give_score_tm", "wf_act_kick_user", "wf_act_mute_triggerer", "wf_act_teleport_to_room", "wf_act_give_reward"
    };
    public static bool Supports(string name) => WiredTemporaryFurnitureActions.Supports(name) || WiredMovementActions.Names.Contains(name) || OtherNames.Contains(name) || WiredBotActions.Names.Contains(name)
        || WiredOctoberActions.Names.Contains(name) || WiredGroupActions.Names.Contains(name) || name is Ui.WiredUiRules.OpenAction or Ui.WiredUiRules.CloseAction
        || Cinematic.WiredCinematicRules.IsAction(name)
        || name is WiredMoveTowards.Box or Speech.WiredSpeechVisibilityRules.Box or UserEffects.WiredUserEffectRules.Give;
    public bool IsNegative => Descriptor.CanonicalName is "wf_act_neg_call_stacks" or "wf_act_neg_send_signal" or "wf_act_neg_log";

    public WiredModernAction(Room room, Item item, WiredBoxDescriptor descriptor, WiredCounterController clocks,
        Action<WiredRuntimeEvent> publish, Action<RoomUser, IEnumerable<Item>, IEnumerable<Item>> walkTransition, WiredRoomLog roomLog, ILogger logger,
        TimeProvider clock, IWiredRewardService rewards, IBotManagementStore botStore, IGameClientManager clients, IItemDataManager definitions,
        IItemTravelStore travelStore, bool transparentWalkTransition = false, Random? movementRandom = null) : base(room, item, descriptor)
    {
        if (!Supports(descriptor.CanonicalName)) {
            throw new ArgumentException("Unknown action.", nameof(descriptor));
        }

        _clocks = clocks;
        _publish = publish;
        _movement = new(walkTransition, transparentWalkTransition);
        _roomLog = roomLog;
        _logger = logger;
        _clock = clock;
        _rewards = rewards;
        _botStore = botStore;
        _clients = clients;
        _definitions = definitions;
        _travelStore = travelStore;
        _random = movementRandom;
    }

    // Saving move_to_dir restarts every furni from the configured direction; the heading is kept only across firings.
    protected override void ConfigurationChanged() => _directions.Clear();

    internal void BindHeadingCollision(Func<WiredRuntimeContext, WiredRuntimeEvent, bool?> enqueue)
    {
        _headingPublisher = _publish;
        _headingCollision = enqueue;
    }

    internal bool WalkBindingIsCurrent(Action<RoomUser, IEnumerable<Item>, IEnumerable<Item>> walk) =>
        _movement.WalkBindingIsCurrent(walk);

    internal void BindCarryPublication(Action<WiredRuntimeContext, IReadOnlyList<RoomUser>> prepare,
        Func<WiredRuntimeContext, RoomUser, WiredMovementComposer, bool> append) =>
        _movement.BindCarryPublication(prepare, append);

    internal bool PublicationBridge => Descriptor.CanonicalName is "wf_act_send_signal" or "wf_act_neg_send_signal"
        or "wf_act_call_stacks" or "wf_act_neg_call_stacks";

    internal bool SupportsPublication(WiredRuntimeContext context)
    {
        var config = context.ConfigurationOf(this);
        var name = Descriptor.CanonicalName;

        if (!TryValidateConfiguration(config, out _, out _)) {
            return false;
        }

        if (PublicationBridge) {
            return true;
        }

        if (context.Policy.Addons.DisableAnimation) {
            return false;
        }

        // Its moves and turns join the furni entries of the firing.
        if (name == "wf_act_move_rotate_user") {
            return true;
        }

        string slot;

        if (name == "wf_act_move_to_dir" && config.IntParams.Length == 4
            && config.IntParams[0] is >= 0 and <= 7 && config.IntParams[1] == 0) {
            slot = "items";
        }
        else if (name == "wf_act_rel_mov" && config.IntParams.Length == 5) {
            slot = "movers";
        }
        // One firing's movers share one WiredMovements.
        else if (name is "wf_act_furni_to_furni" or WiredMoveTowards.Box) {
            slot = "movers";
        }
        // All Move/Rotate boxes of one firing, with or without the projectile add-on, share one WiredMovements.
        else if (name == "wf_act_move_rotate") {
            slot = "movers";
        }
        // A receiver that fires twice in one tick sends one WiredMovements with one entry per furni, from its tile at the start of the tick
        // to where it ends, also when it ends where it started.
        else if (name == "wf_act_furni_to_user") {
            slot = "movers";
        }
        // A group's moves also go out in one WiredMovements.
        else if (name == "wf_act_move_furni_as_group" && config.IntParams.Length == 6) {
            slot = "movers";
        }
        // A firing that restores only the position of several furni, with or without the altitude, sends all their moves in one WiredMovements.
        else if (name == "wf_act_match_to_sshot" && config.IntParams.Length == 5
            && config.IntParams.Take(3).SequenceEqual(new[] { 0, 0, 1 }) && config.IntParams[3] is 0 or 1
            && config.Snapshots.All(snapshot => snapshot.Wall == null)) {
            slot = "movers";
        }
        else {
            return false;
        }

        return Furni(context, config, slot).All(item => WiredRoomMovement.PlainPublicationItem(item) || name == "wf_act_move_rotate" && EmptyPlainSeat(context, item));
    }

    // A seat with a user on it sends its own WiredMovements.
    private static bool EmptyPlainSeat(WiredRuntimeContext context, Item item) => item.IsFloorItem && item.Definition.IsSeat
        && item.Definition.InteractionType == InteractionType.None
        && WiredRoomOperations.Footprint(item, item.GetX, item.GetY, item.Rotation).All(point => context.Room.GetGameMap().GetRoomUsers(point).Count == 0);


    public override bool Execute(WiredRuntimeContext context)
    {
        var config = context.ConfigurationOf(this);

        if (WiredNativeEditorProjection.Supports(Descriptor.CanonicalName)
            && !WiredNativeEditorProjection.IsBound(Item.Id, Descriptor, config)) {
            return false;
        }

        if (!TryValidateConfiguration(config, out config, out _)) {
            return false;
        }

        var name = Descriptor.CanonicalName;

        if (name == "wf_act_give_reward") {
            return _rewards.Execute(Item, context, config);
        }

        if (WiredOctoberActions.Names.Contains(name)) {
            var native = config;

            return WiredOctoberActions.Execute(name, this, context, config, slot => Furni(context, native, slot), slot => Users(context, native, slot));
        }

        if (WiredGroupActions.Names.Contains(name)) {
            var native = config;

            return WiredGroupActions.Execute(name, context, config, Users(context, native, "users"));
        }

        if (name is Ui.WiredUiRules.OpenAction or Ui.WiredUiRules.CloseAction) {
            var native = config;

            return WiredUiBoxes.Execute(name, context, config, WiredUiBoxes.Picks(config, () => Furni(context, native, "items")), Users(context, native, "users"));
        }

        if (Cinematic.WiredCinematicRules.IsAction(name)) {
            var native = config;

            return Cinematic.WiredCinematicActions.Execute(name, context, config, slot => Furni(context, native, slot), slot => Users(context, native, slot),
                _random ?? Random.Shared);
        }

        if (name == UserEffects.WiredUserEffectRules.Give) {
            return UserEffects.WiredUserEffects.Give(config, () => Furni(context, config, "effects"), Users(context, config, "users"), _random ?? Random.Shared);
        }

        if (name == Speech.WiredSpeechVisibilityRules.Box) {
            context.Room.GetWired().LimitSpeech(Users(context, config, "users"), config.IntParams[0]);

            return true;
        }

        if (name == WiredMoveTowards.Box) {
            var towards = Furni(context, config, "movers").Where(item => item.IsFloorItem).ToArray();
            var riders = WiredRoomMovement.CapturePassengers(context, towards);

            return WiredMoveTowards.Execute(context, config, towards, Furni(context, config, "targets").Where(item => item.IsFloorItem).ToArray(),
                Users(context, config, "users"), _random ?? Random.Shared,
                (item, tile) => _movement.MoveFurniture(context, item, tile.X, tile.Y, item.Rotation, null, passengers: riders));
        }

        if (WiredTemporaryFurnitureActions.Supports(name)) {
            return WiredTemporaryFurnitureActions.Execute(name, Item, context, config, _definitions);
        }

        if (name == "wf_act_teleport_to_room") {
            return WiredRoomForwarding.Execute(context, config, _logger, _travelStore, _movement);
        }

        if (WiredBotActions.Names.Contains(name)) {
            return WiredBotActions.Execute(name, context, config, _movement, _botStore, (bot, item) => Teleport(context, bot, item, false));
        }

        if (WiredMovementActions.Names.Contains(name)) {
            return ExecuteMovement(name, context, config);
        }

        // Reset timers always covers the whole room, unlimited, so it resolves its own targets.
        var items = name != "wf_act_reset_timers" && config.FurniSources.ContainsKey("items") ? Furni(context, config, "items") : [];

        var changed = false;

        switch (name) {
            case "wf_act_join_team":
            case "wf_act_leave_team":
                return ChangeTeam(name, context, config);
            case "wf_act_give_score":
            case "wf_act_give_score_tm":
                return GiveScore(name, context, config);
            case "wf_act_kick_user":
            case "wf_act_mute_triggerer":
                return ModerateUsers(name, context, config);
            case "wf_act_freeze":
            case "wf_act_unfreeze":
                var avatarState = WiredAvatarState.For(context.Room);

                foreach (var user in Users(context, config, "users")) {
                    changed |= name == "wf_act_freeze" ? avatarState.FreezeUser(user, Param(config, 0), Param(config, 1) == 1) : avatarState.Thaw(user);
                }

                return changed;
            case "wf_act_chase":
            case "wf_act_flee":
                return ChaseOrFlee(name, context, items);
            case "wf_act_move_to_dir":
                return MoveInDirection(context, config, items);
            case "wf_act_move_rotate_user":
                return MoveOrRotateUsers(context, config);
            case "wf_act_control_clock":
                foreach (var item in items) {
                    changed |= _clocks.Control(item, Param(config, 0), context.NowMilliseconds, WiredClockOrigin.ModernWired, context.Event.Actor);
                }

                return changed;
            case "wf_act_adjust_clock":
                foreach (var item in items) {
                    changed |= _clocks.Adjust(item, Param(config, 0), Param(config, 2), Param(config, 3), WiredClockOrigin.ModernWired,
                        context.NowMilliseconds);
                }

                return changed;
            case "wf_act_reset_timers":
                var resetAt = _clock.GetUtcNow();
                context.Room.RestartTimerAt(resetAt,
                    resetAt.AddMilliseconds(Triggers.WiredTimedTriggers.FirstRoomTickAfter(context.NowMilliseconds) - context.NowMilliseconds));
                // The room timer belongs to the whole room; a furni limit add-on must not pick which timers restart.
                context.Operations.ResetTimers(context.Targets.ResolveFurni(context, [], WiredSources.AllRoom, raw: true));

                return true;
            case "wf_act_call_stacks":
            case "wf_act_neg_call_stacks":
                return context.Operations.CallStacks(context, items.Where(item => item.GetX != Item.GetX || item.GetY != Item.GetY), IsNegative);
            case "wf_act_send_signal":
            case "wf_act_neg_send_signal":
                var forwarded = Furni(context, config, "forwarded", true).Select(item => item.Id).ToArray();
                var users = Users(context, config, "users").Select(user => user.VirtualId).ToArray();
                var furniBatches = Param(config, 3) == 1 ? forwarded.Select(id => new[] { id }).ToArray() : [forwarded];
                // Split user signals run in a new random order each firing, whatever the selection order.
                var userBatches = Param(config, 4) == 1 ? users.Select(id => new[] { id }).ToArray() : [users];
                (_random ?? Random.Shared).Shuffle(userBatches);

                foreach (var furni in furniBatches) {
                    foreach (var avatars in userBatches) {
                        changed |= context.Operations.SendSignal(context, items, new(furni, avatars), IsNegative);
                    }
                }

                return changed;
            case "wf_act_log":
            case "wf_act_neg_log":
                if (config.Text.Length == 0) {
                    return false;
                }

                var message = context.Policy.FormatText(context, config.Text);
                _roomLog.Append(Param(config, 0), WiredLogSource.WiredLog, Item.Id, Descriptor.CanonicalName, message, _clock.GetUtcNow());

                return true;
            case "wf_act_show_message":
                if (config.Text.Length == 0) {
                    return false;
                }

                foreach (var user in Users(context, config, "users")) {
                    changed |= WiredActionVerbs.ShowMessage(context, user, () => FormatLegacyText(context, user, config.Text), Param(config, 1) != 0, Param(config, 2), Param(config, 3, -1));
                }

                return changed;
            case "wf_act_click_conf":
                foreach (var user in Users(context, config, "users")) {
                    var client = user.GetClient();

                    if (client == null) {
                        continue;
                    }

                    client.Send(new WiredClickSettingsComposer(Param(config, 0), Param(config, 1)));
                    changed = true;
                }

                return changed;
            default:
                throw new InvalidOperationException("Action has no executor.");
        }
    }

    // A "<...>" segment of Show Message text is removed (brackets included) at output; the stored text is untouched.
    // Unknown $(name) placeholders are left literal by the text formatters.
    internal static string StripAngleSegments(string text)
    {
        string previous;

        do {
            previous = text;
            text = AngleSegment.Replace(text, "");
        } while (text != previous);

        return text;
    }

    private static readonly System.Text.RegularExpressions.Regex AngleSegment = new("<[^<>]*>", System.Text.RegularExpressions.RegexOptions.Compiled);

    private string FormatLegacyText(WiredRuntimeContext context, RoomUser user, string text) =>
        context.Policy.FormatText(context, StripAngleSegments(text).Replace("%USERNAME%", user.GetUsername(), StringComparison.Ordinal)
            .Replace("%ROOMNAME%", context.Room.Name ?? "", StringComparison.Ordinal)
            .Replace("%USERCOUNT%", context.Room.UserCount.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("%USERSONLINE%", _clients.Count.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal));
}
