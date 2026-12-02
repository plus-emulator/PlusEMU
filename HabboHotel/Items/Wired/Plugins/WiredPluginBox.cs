using Plus.HabboHotel.Items.Wired.Configuration;
using Plus.HabboHotel.Items.Wired.Modern;
using Plus.HabboHotel.Items.Wired.Modern.Actions;
using Plus.HabboHotel.Items.Wired.Runtime;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.Games.Teams;
using Plus.Plugin.Protocol;
using Plus.Plugins;

namespace Plus.HabboHotel.Items.Wired.Plugins;

/// <summary>Stands for a Wired box of a plugin. It keeps only the box name and asks the plugin that serves the name on each run.</summary>
internal abstract class WiredPluginBox : WiredModernBox
{
    private readonly Func<IPluginHookGate?> _gate;

    protected WiredPluginBox(Room room, Item item, WiredBoxDescriptor descriptor, Func<IPluginHookGate?> gate) : base(room, item, descriptor) => _gate = gate;

    public WiredPluginDefinition Definition => Descriptor.Plugin!;

    public override bool TryValidateConfiguration(WiredConfiguration proposed, out WiredConfiguration validated, out string error) =>
        WiredNativeEditorProjection.TryValidateRuntime(Item, Descriptor, proposed, out validated, out error);

    /// <summary>The question for the plugin, with the parts of the context that the box asked for.</summary>
    internal WiredHookRequest Request(WiredRuntimeContext context, IReadOnlyList<RoomUser> actors)
    {
        var config = context.ConfigurationOf(this);
        var needs = Definition.Needs;
        var @event = context.Event;
        var picked = needs.HasFlag(WiredNeeds.PickedFurni) || needs.HasFlag(WiredNeeds.AvatarsOnPicked) || needs.HasFlag(WiredNeeds.AvatarsNearPicked)
            ? PickedFurni(context, config) : [];

        return new(
            (int)context.Room.Id,
            [.. config.IntParams],
            config.Text,
            [.. config.SelectedItems.Where(Fits).Select(id => (int)id)],
            (int)Math.Min(int.MaxValue, WiredConfigurationLimits.DelayMilliseconds(config.Delay)),
            WiredEventNames.Of(@event.Kind),
            @event.Message,
            @event.Team is >= 0 and <= 4 ? (byte)@event.Team : (byte)0,
            @event.Value,
            @event.PluginEvent,
            @event.Code,
            needs.HasFlag(WiredNeeds.Actor) ? [.. Actors(context, config, actors).Select(Avatar)] : [],
            needs.HasFlag(WiredNeeds.EventFurni) && @event.EventItem is { } eventItem && Fits(eventItem.Id) ? [GamePlugins.Furni(eventItem)] : [],
            needs.HasFlag(WiredNeeds.Selection) ? [.. context.Selected.UserIds.Order()] : [],
            needs.HasFlag(WiredNeeds.Selection) ? [.. context.Selected.FurniIds.Where(Fits).Order().Select(id => (int)id)] : [],
            needs.HasFlag(WiredNeeds.PickedFurni) ? [.. picked.Select(GamePlugins.Furni)] : [],
            [.. Avatars(context, needs, picked).Select(Avatar)],
            needs.HasFlag(WiredNeeds.Teams) && WiredGameState.GameRunning(context.Room),
            needs.HasFlag(WiredNeeds.Teams) ? Teams(context) : []);
    }

    protected PluginHookOutcome Ask(WiredRuntimeContext context, in WiredHookRequest request, out WiredHookAnswer answer)
    {
        answer = default;

        return _gate() is { } gate ? gate.Ask(context.Room, Definition, request, out answer) : PluginHookOutcome.NotRunning;
    }

    /// <summary>The avatars of the box's avatar source. Without a source, or with the source "avatar of the event", the avatars of the event.</summary>
    private IEnumerable<RoomUser> Actors(WiredRuntimeContext context, WiredConfiguration config, IReadOnlyList<RoomUser> actors) =>
        config.UserSources.TryGetValue("users", out var source) && source != WiredSources.Trigger
            ? Users(context, config, "users").OrderBy(user => user.VirtualId) : actors;

    private Item[] PickedFurni(WiredRuntimeContext context, WiredConfiguration config) =>
        config.FurniSources.ContainsKey("items") ? [.. Furni(context, config, "items").Where(item => Fits(item.Id))] : [];

    private static IEnumerable<RoomUser> Avatars(WiredRuntimeContext context, WiredNeeds needs, Item[] picked)
    {
        var room = context.Room;

        if (needs.HasFlag(WiredNeeds.RoomAvatars)) {
            return context.Targets.AllUsers().Where(user => user.IsAttachedTo(room)).DistinctBy(user => user.VirtualId).OrderBy(user => user.VirtualId);
        }

        var near = needs.HasFlag(WiredNeeds.AvatarsNearPicked);

        if (!near && !needs.HasFlag(WiredNeeds.AvatarsOnPicked)) {
            return [];
        }

        var map = room.GetGameMap();
        var tiles = new HashSet<(int X, int Y)>();

        foreach (var tile in picked.Where(item => item.IsFloorItem).SelectMany(item => WiredRoomOperations.Footprint(item, item.GetX, item.GetY, item.Rotation))) {
            for (var dx = near ? -1 : 0; dx <= (near ? 1 : 0); dx++) {
                for (var dy = near ? -1 : 0; dy <= (near ? 1 : 0); dy++) {
                    tiles.Add((tile.X + dx, tile.Y + dy));
                }
            }
        }

        return tiles.Where(tile => map.ValidTile(tile.X, tile.Y)).SelectMany(tile => map.GetRoomUsers(new(tile.X, tile.Y)))
            .DistinctBy(user => user.VirtualId).OrderBy(user => user.VirtualId);
    }

    /// <summary>The teams as the built-in team conditions see them: the team of each avatar, and the score of the room's game.</summary>
    private static WiredTeam[] Teams(WiredRuntimeContext context)
    {
        var points = context.Room.GetGameManager().Points;
        var users = context.Targets.AllUsers().Where(user => user.IsAttachedTo(context.Room)).ToArray();

        return [.. Enumerable.Range(1, 4).Select(team => new WiredTeam((byte)team, team < points.Length ? points[team] : 0,
            [.. users.Where(user => (int)user.Team == team).Select(user => user.VirtualId).Order()]))];
    }

    internal static WiredAvatar Avatar(RoomUser user) => new(user.VirtualId, user.IsBot ? 0 : user.HabboId, user.GetUsername() ?? "", user.X, user.Y, user.Z,
        user.RotBody, user.Team is >= Team.None and <= Team.Yellow ? (byte)user.Team : (byte)0, user.CurrentEffect, user.CarryItemId, user.IsBot);

    // The SDK carries furni ids as int. A furni with a larger id is left out, as in events.
    private static bool Fits(uint id) => id <= int.MaxValue;
}

internal sealed class WiredPluginEffect(Room room, Item item, WiredBoxDescriptor descriptor, Func<IPluginHookGate?> gate)
    : WiredPluginBox(room, item, descriptor, gate), IWiredContextualAction
{
    private WiredRoomMovement? _movement;

    public bool IsNegative => Definition.Else;

    internal WiredRoomMovement Movement => _movement ??= new(Instance.GetWired().DispatchWalkTransition, transparentWalkTransition: true);

    /// <summary>True when the plugin answered and at least one of its actions was applied.</summary>
    public override bool Execute(WiredRuntimeContext context)
    {
        var request = Request(context, context.Event.Actor is { } actor ? [actor] : []);

        return Ask(context, request, out var answer) == PluginHookOutcome.Answered && WiredPluginActions.Apply(context, this, answer.Actions) > 0;
    }
}

internal sealed class WiredPluginCondition(Room room, Item item, WiredBoxDescriptor descriptor, Func<IPluginHookGate?> gate)
    : WiredPluginBox(room, item, descriptor, gate), IWiredTriStateCondition
{
    public override bool Execute(WiredRuntimeContext context) => Evaluate(context) == WiredConditionResult.Passed;

    public WiredConditionResult Evaluate(WiredRuntimeContext context) => EvaluateAny(context, context.Event.Actor is { } actor ? [actor] : []);

    /// <summary>Asks once about several avatars. One avatar that passes is enough.</summary>
    public WiredConditionResult EvaluateAny(WiredRuntimeContext context, IReadOnlyList<RoomUser> actors)
    {
        if (Ask(context, Request(context, actors), out var answer) != PluginHookOutcome.Answered) {
            return WiredConditionResult.Skipped;
        }

        return answer.Passes.Any(pass => pass == 1) ? WiredConditionResult.Passed : WiredConditionResult.Failed;
    }
}

internal sealed class WiredPluginTrigger(Room room, Item item, WiredBoxDescriptor descriptor, Func<IPluginHookGate?> gate)
    : WiredPluginBox(room, item, descriptor, gate), IWiredContextualTrigger
{
    public IReadOnlyCollection<WiredEventKind> Events { get; } = [WiredEventKind.Plugin];

    /// <summary>True for the trigger's own name, and for its key when it has a match slot. A trigger never asks its plugin.</summary>
    public override bool Execute(WiredRuntimeContext context) => context.Event.Kind == WiredEventKind.Plugin
        && string.Equals(context.Event.PluginEvent, Descriptor.CanonicalName, StringComparison.OrdinalIgnoreCase)
        && (Definition.MatchSlot < 0 || Param(context.ConfigurationOf(this), Definition.MatchSlot) == context.Event.Code);

    public bool HidesChat(WiredRuntimeContext context) => false;
}
