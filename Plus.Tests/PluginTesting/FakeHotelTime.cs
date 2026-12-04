using Microsoft.Extensions.DependencyInjection;
using Plus.Plugin.Testing;

namespace Plus.Tests.PluginTesting;

internal static class FakeHotelTime
{
    /// <summary>The time that the plugin reads from <see cref="TimeProvider"/>.</summary>
    public static DateTime UtcNow(this FakeHotel hotel) => hotel.Services.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime;
}
