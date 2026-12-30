namespace Plus.Plugins;

/// <summary>Lets a plugin make a set number of calls per second. Only the reader thread of its process uses it.</summary>
internal sealed class PluginCallBudget(TimeProvider? clock = null)
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private double _left = -1;
    private long _lastRefill;

    public bool TryTake(int perSecond)
    {
        var now = _clock.GetTimestamp();

        if (_left < 0) {
            _left = perSecond;
        }
        else {
            _left = Math.Min(perSecond, _left + (_clock.GetElapsedTime(_lastRefill, now).TotalSeconds * perSecond));
        }

        _lastRefill = now;

        if (_left < 1) {
            return false;
        }

        _left--;

        return true;
    }
}
