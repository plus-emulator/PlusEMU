using Microsoft.Extensions.Logging;
using Plus.Core;

namespace Plus.HabboHotel.Catalog.LimitedSales;

/// <summary>Moves the limited sales on, also those whose time ended while the hotel was off.</summary>
public sealed class LimitedSaleClock(ILimitedSaleService sales, TimeProvider clock, ILogger<LimitedSaleClock> logger) : IStartable, IDisposable
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);
    private readonly PeriodicTimer _timer = new(Interval, clock);

    // After the catalog and the furni definitions.
    public int StartOrder => 40;

    public Task Start()
    {
        _ = Task.Run(Run);

        return Task.CompletedTask;
    }

    private async Task Run()
    {
        do {
            try {
                sales.Advance();
            }
            catch (Exception exception) {
                logger.LogError(exception, "A round of the limited sales failed; the next one tries again");
            }
        } while (await _timer.WaitForNextTickAsync());
    }

    public void Dispose() => _timer.Dispose();
}
