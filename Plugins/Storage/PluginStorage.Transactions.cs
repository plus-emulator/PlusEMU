using Microsoft.Extensions.Logging;
using MySqlConnector;

namespace Plus.Plugins.Storage;

internal sealed partial class PluginStorage
{
    private const int OpenTransactionsPerPlugin = 4;
    private const int RememberedExpiries = 256;
    private static readonly TimeSpan TransactionTime = TimeSpan.FromSeconds(10);

    private readonly Dictionary<uint, OpenTransaction> _transactions = new();
    private readonly Dictionary<uint, string> _expired = new();
    private readonly Queue<uint> _expiryOrder = new();
    private uint _lastTransaction;

    public async Task<uint> BeginAsync(string pluginId)
    {
        OpenTransaction entry;

        lock (_transactions) {
            if (_transactions.Values.Count(t => t.PluginId == pluginId) >= OpenTransactionsPerPlugin) {
                throw new PluginStorageException($"A plugin can have at most {OpenTransactionsPerPlugin} open transactions.");
            }

            uint number;

            do {
                number = unchecked(++_lastTransaction);
            } while (number == 0 || _transactions.ContainsKey(number) || _expired.ContainsKey(number));

            entry = new OpenTransaction(pluginId, number);
            entry.Gate.Wait();
            _transactions[number] = entry;
        }

        try {
            await Guard(pluginId, "open a transaction", async () =>
            {
                entry.Connection = await OpenAsync();
                entry.Transaction = await entry.Connection.BeginTransactionAsync();

                return 0;
            });
            entry.Timer = _clock.CreateTimer(_ => _ = ExpireAsync(entry), null, TransactionTime, Timeout.InfiniteTimeSpan);
        }
        catch {
            lock (_transactions) {
                _transactions.Remove(entry.Number);
            }

            entry.Gate.Release();
            await EndAsync(entry, commit: false);

            throw;
        }

        entry.Gate.Release();

        return entry.Number;
    }

    public async Task CommitAsync(string pluginId, uint transaction)
    {
        var entry = Take(pluginId, transaction);
        await Guard(pluginId, "commit the transaction", () => EndAsync(entry, commit: true));
    }

    public async Task RollbackAsync(string pluginId, uint transaction)
    {
        var entry = Take(pluginId, transaction);
        await Guard(pluginId, "roll back the transaction", () => EndAsync(entry, commit: false));
    }

    public void Abandon(string pluginId)
    {
        List<OpenTransaction> abandoned;

        lock (_transactions) {
            abandoned = _transactions.Values.Where(t => t.PluginId == pluginId).ToList();

            foreach (var entry in abandoned) {
                _transactions.Remove(entry.Number);
            }
        }

        foreach (var entry in abandoned) {
            _ = EndQuietlyAsync(entry);
        }
    }

    private async Task<T> UseAsync<T>(string pluginId, uint transaction, string action, Func<MySqlConnection, MySqlTransaction?, Task<T>> work)
    {
        var entry = Find(pluginId, transaction, remove: false);
        await entry.Gate.WaitAsync();

        try {
            if (entry.Ended) {
                throw new PluginStorageException(Gone(pluginId, transaction));
            }

            return await Guard(pluginId, action, () => work(entry.Connection!, entry.Transaction));
        }
        finally {
            entry.Gate.Release();
        }
    }

    private OpenTransaction Take(string pluginId, uint transaction) => Find(pluginId, transaction, remove: true);

    private OpenTransaction Find(string pluginId, uint transaction, bool remove)
    {
        lock (_transactions) {
            if (!_transactions.TryGetValue(transaction, out var entry) || entry.PluginId != pluginId) {
                throw new PluginStorageException(Gone(pluginId, transaction));
            }

            if (remove) {
                _transactions.Remove(transaction);
            }

            return entry;
        }
    }

    private string Gone(string pluginId, uint transaction)
    {
        lock (_transactions) {
            return _expired.TryGetValue(transaction, out var owner) && owner == pluginId
                ? $"The transaction {transaction} was open longer than {TransactionTime.TotalSeconds:0} seconds and was rolled back."
                : $"There is no open transaction {transaction}.";
        }
    }

    private async Task ExpireAsync(OpenTransaction entry)
    {
        lock (_transactions) {
            if (!_transactions.Remove(entry.Number)) {
                return;
            }

            _expired[entry.Number] = entry.PluginId;
            _expiryOrder.Enqueue(entry.Number);

            while (_expiryOrder.Count > RememberedExpiries) {
                _expired.Remove(_expiryOrder.Dequeue());
            }
        }

        await EndQuietlyAsync(entry);
    }

    private async Task EndQuietlyAsync(OpenTransaction entry)
    {
        try {
            await EndAsync(entry, commit: false);
        }
        catch (Exception e) {
            _logger.LogWarning(e, "Plugin {Plugin} storage could not roll back transaction {Transaction}", entry.PluginId, entry.Number);
        }
    }

    /// <summary>Commits or rolls back once, after the query that runs in the transaction is done, and gives the connection back.</summary>
    private static async Task<int> EndAsync(OpenTransaction entry, bool commit)
    {
        await entry.Gate.WaitAsync();

        try {
            if (entry.Ended) {
                return 0;
            }

            entry.Ended = true;
            entry.Timer?.Dispose();

            if (entry.Transaction != null) {
                if (commit) {
                    await entry.Transaction.CommitAsync();
                }
                else {
                    await entry.Transaction.RollbackAsync();
                }
            }

            return 0;
        }
        finally {
            if (entry.Connection != null) {
                await entry.Connection.DisposeAsync();
            }

            entry.Gate.Release();
        }
    }

    private sealed class OpenTransaction(string pluginId, uint number)
    {
        public string PluginId { get; } = pluginId;
        public uint Number { get; } = number;

        /// <summary>One statement at a time runs on the connection.</summary>
        public SemaphoreSlim Gate { get; } = new(1, 1);

        public MySqlConnection? Connection { get; set; }
        public MySqlTransaction? Transaction { get; set; }
        public ITimer? Timer { get; set; }
        public bool Ended { get; set; }
    }
}
