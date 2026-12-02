using Plus.HabboHotel.Items.Wired.Runtime;

namespace Plus.HabboHotel.Items.Wired.Plugins;

public enum WiredConditionResult
{
    Failed,
    Passed,

    /// <summary>The condition has no answer. The firing ends, and neither the actions nor the "else" actions run.</summary>
    Skipped,
}

public interface IWiredTriStateCondition : IWiredContextualItem
{
    WiredConditionResult Evaluate(WiredRuntimeContext context);
}
