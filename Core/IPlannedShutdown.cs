using Plus.Utilities.DependencyInjection;

namespace Plus.Core;

[Singleton]
public interface IPlannedShutdown
{
    bool IsPending { get; }

    bool TrySchedule(int minutes, int durationMinutes);
}
