namespace Plus.Communication.Abstractions;

internal sealed class ClientLoginDeadline : IDisposable
{
    internal static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);
    private readonly TimeProvider _clock;
    private readonly long _openedAt;
    private readonly ITimer _timer;
    private bool _loggingIn;
    private bool _deadlinePassed;

    internal ClientLoginDeadline(TimeProvider clock, TimerCallback callback, object state)
    {
        _clock = clock;
        _openedAt = clock.GetTimestamp();
        _timer = clock.CreateTimer(callback, state, Interval, Timeout.InfiniteTimeSpan);
    }

    internal void BeginLogin() => _loggingIn = true;

    internal bool EndLogin()
    {
        _loggingIn = false;

        return _deadlinePassed;
    }

    internal bool TryExtend()
    {
        if (!_loggingIn || _deadlinePassed) {
            return false;
        }

        _deadlinePassed = true;
        // A late timer callback must not extend the limit past one minute from opening.
        var remaining = Interval + Interval - _clock.GetElapsedTime(_openedAt);

        return remaining > TimeSpan.Zero && _timer.Change(remaining, Timeout.InfiniteTimeSpan);
    }

    public void Dispose() => _timer.Dispose();
}
