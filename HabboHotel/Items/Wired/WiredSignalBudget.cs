namespace Plus.HabboHotel.Items.Wired;

// The window bounds bursts. The chain count bounds a loop that resumes in a later window.
internal sealed class WiredSignalBudget(Func<long> now)
{
    private const int MaxRuns = 100;
    private readonly Dictionary<IWiredItem, int> _runs = [];
    private long _window = -1;

    internal bool Exhausted(IWiredItem trigger, Dictionary<IWiredItem, int>? chain)
    {
        if (chain?.GetValueOrDefault(trigger) >= MaxRuns) {
            return true;
        }

        var window = now() / WiredFlashStates.StateUpdateMilliseconds;

        if (window != _window) {
            _window = window;
            _runs.Clear();
        }

        return _runs.GetValueOrDefault(trigger) >= MaxRuns;
    }

    internal void Record(IWiredItem trigger, Dictionary<IWiredItem, int>? chain)
    {
        _runs[trigger] = _runs.GetValueOrDefault(trigger) + 1;

        if (chain != null) {
            chain[trigger] = chain.GetValueOrDefault(trigger) + 1;
        }
    }
}
