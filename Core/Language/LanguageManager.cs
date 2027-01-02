using Dapper;
using Microsoft.Extensions.Logging;
using Plus.Database;

namespace Plus.Core.Language;

public class LanguageManager : ILanguageManager
{
    private readonly IDatabase _database;
    private readonly ILogger<LanguageManager> _logger;
    private readonly Lock _ensureLock = new();
    private volatile int _forgets;
    private Dictionary<string, string> _values = new(0);

    public LanguageManager(IDatabase database, ILogger<LanguageManager> logger)
    {
        _database = database;
        _logger = logger;
    }

    public async Task Reload()
    {
        while (true) {
            var forgets = _forgets;
            using var connection = _database.Connection();
            var values = (await connection.QueryAsync<(string, string)>("SELECT `key`, `value` FROM `server_locale`")).ToDictionary(x => x.Item1, x => x.Item2);

            lock (_ensureLock) {
                // The rows that were read may hold keys that were deleted since then.
                if (forgets == _forgets) {
                    _values = values;

                    break;
                }
            }
        }

        _logger.LogInformation("Loaded " + _values.Count + " language locales.");
        Reloaded?.Invoke();
    }

    public event Action? Reloaded;

    public string Ensure(string key, string defaultValue)
    {
        // A text row can have no value. Such a row counts as missing, so the plugin gets its own default.
        if (_values.TryGetValue(key, out var stored) && stored != null) {
            return stored;
        }

        using (var connection = _database.Connection()) {
            connection.Execute("INSERT IGNORE INTO `server_locale` (`key`, `value`) VALUES (@key, @value)", new { key, value = defaultValue });
            stored = connection.QuerySingle<string?>("SELECT `value` FROM `server_locale` WHERE `key` = @key", new { key }) ?? defaultValue;
        }

        lock (_ensureLock) {
            _values = new(_values) { [key] = stored };
        }

        return stored;
    }

    public void Forget(IReadOnlyCollection<string> keys)
    {
        lock (_ensureLock) {
            _forgets++;
            _values = _values.Where(text => !keys.Contains(text.Key)).ToDictionary();
        }
    }

    public string TryGetValue(string value) => _values.ContainsKey(value) ? _values[value] : $"No language locale found for [{value}]";
}
