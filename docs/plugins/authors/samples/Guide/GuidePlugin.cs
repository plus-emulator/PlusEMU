using Microsoft.Extensions.DependencyInjection;
using Plus.Plugin;

namespace Guide;

#region entry
public sealed class GuidePlugin : PluginBase
{
    public override void Configure(IPluginBuilder builder) => builder.Services.AddSingleton<Points>().AddSingleton<PointsTransfer>();

    public override ValueTask StartAsync(IPluginContext context, CancellationToken cancellation)
    {
        var log = context.Services.GetRequiredService<IPluginLog>();
        var settings = context.Services.GetRequiredService<ISettings<GuideSettings>>();
        log.Info($"{context.Plugin.Id} {context.Plugin.Version} gives {settings.Value.PointsPerDay} points per day.");
        settings.Changed += () => log.Info($"Now {settings.Value.PointsPerDay} points per day.");

        return ValueTask.CompletedTask;
    }
}
#endregion

#region service
/// <summary>A service of the plugin. Every class of the plugin can ask for it in its constructor.</summary>
public sealed class Points(IStorage storage)
{
    public ValueTask<long> AddAsync(PlayerId player, long amount) => storage.Table<PointsRow>().AddAsync(row => row.Points, amount, player);
}
#endregion
