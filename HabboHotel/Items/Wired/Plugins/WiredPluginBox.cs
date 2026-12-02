using Plus.HabboHotel.Items.Wired.Configuration;
using Plus.HabboHotel.Items.Wired.Modern.Actions;
using Plus.HabboHotel.Items.Wired.Runtime;
using Plus.HabboHotel.Rooms;
using Plus.Plugin.Protocol;

namespace Plus.HabboHotel.Items.Wired.Plugins;

/// <summary>Stands for a Wired box of a plugin. It keeps only the box name and asks the plugin that serves the name on each run.</summary>
internal abstract class WiredPluginBox : WiredModernBox
{
    private readonly Func<IPluginHookGate?> _gate;

    protected WiredPluginBox(Room room, Item item, WiredBoxDescriptor descriptor, Func<IPluginHookGate?> gate) : base(room, item, descriptor) => _gate = gate;

    public WiredPluginDefinition Definition => Descriptor.Plugin!;

    public override bool TryValidateConfiguration(WiredConfiguration proposed, out WiredConfiguration validated, out string error) =>
        throw new NotImplementedException();

    /// <summary>The question for the plugin, with the parts of the context that the box asked for.</summary>
    internal WiredHookRequest Request(WiredRuntimeContext context, IReadOnlyList<RoomUser> actors) => throw new NotImplementedException();

    protected PluginHookOutcome Ask(WiredRuntimeContext context, in WiredHookRequest request, out WiredHookAnswer answer) =>
        throw new NotImplementedException();
}

internal sealed class WiredPluginEffect(Room room, Item item, WiredBoxDescriptor descriptor, Func<IPluginHookGate?> gate)
    : WiredPluginBox(room, item, descriptor, gate), IWiredContextualAction
{
    public bool IsNegative => Definition.Else;

    /// <summary>True when the plugin answered and at least one of its actions was applied.</summary>
    public override bool Execute(WiredRuntimeContext context) => throw new NotImplementedException();
}

internal sealed class WiredPluginCondition(Room room, Item item, WiredBoxDescriptor descriptor, Func<IPluginHookGate?> gate)
    : WiredPluginBox(room, item, descriptor, gate), IWiredTriStateCondition
{
    public override bool Execute(WiredRuntimeContext context) => Evaluate(context) == WiredConditionResult.Passed;

    public WiredConditionResult Evaluate(WiredRuntimeContext context) => throw new NotImplementedException();

    /// <summary>Asks once about several avatars. One avatar that passes is enough.</summary>
    public WiredConditionResult EvaluateAny(WiredRuntimeContext context, IReadOnlyList<RoomUser> actors) => throw new NotImplementedException();
}

internal sealed class WiredPluginTrigger(Room room, Item item, WiredBoxDescriptor descriptor, Func<IPluginHookGate?> gate)
    : WiredPluginBox(room, item, descriptor, gate), IWiredContextualTrigger
{
    public IReadOnlyCollection<WiredEventKind> Events { get; } = [WiredEventKind.Plugin];

    public override bool Execute(WiredRuntimeContext context) => throw new NotImplementedException();

    public bool HidesChat(WiredRuntimeContext context) => false;
}
