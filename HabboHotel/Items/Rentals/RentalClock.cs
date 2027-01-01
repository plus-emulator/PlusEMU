using Microsoft.Extensions.Logging;
using Plus.Core;
using Plus.HabboHotel.Rooms.RentableSpaces;

namespace Plus.HabboHotel.Items.Rentals;

/// <summary>Ends the rents whose time is over, also those that ended while the hotel was off.</summary>
public sealed class RentalClock(IFurniRentalService furni, IRentableSpaceService spaces, TimeProvider clock, ILogger<RentalClock> logger) : IStartable, IDisposable
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(5);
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
            Attempt(furni.RemoveExpired);
            Attempt(spaces.EndExpired);
        } while (await _timer.WaitForNextTickAsync());
    }

    private void Attempt(Action round)
    {
        try {
            round();
        }
        catch (Exception exception) {
            logger.LogError(exception, "A round of the rental clock failed; the next one tries again");
        }
    }

    public void Dispose() => _timer.Dispose();
}
