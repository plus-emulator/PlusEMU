using Plus.Plugin.Protocol;

namespace Plus.Plugins;

internal sealed partial class PluginManager
{
    /// <summary>Runs a call of the rooms API of plugins.</summary>
    private Task<(CallOutcome Outcome, byte[] Answer)> RoomCallAsync(Entry member, Call call) => Task.FromResult<(CallOutcome, byte[])>((CallStatus.Unavailable, []));
}
