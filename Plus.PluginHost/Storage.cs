using Plus.Plugin;

namespace Plus.PluginHost;

/// <summary>The tables of one plugin.</summary>
internal sealed class HostStorage(PluginInstance plugin) : IStorage
{
    public ITable<TRow> Table<TRow>() where TRow : class, new() => throw new NotSupportedException(PluginPlayer.NotYet);

    public ValueTask TransactionAsync(Func<IStorage, ValueTask> work) => throw new NotSupportedException(PluginPlayer.NotYet);
}
