using Dapper;
using Microsoft.Extensions.Logging;
using Plus.Database;

namespace Plus.Core.Settings;

public class SettingsManager : ISettingsManager
{
    private readonly IDatabase _database;
    private readonly ILogger<SettingsManager> _logger;
    private readonly Lock _ensureLock = new();
    private volatile int _forgets;
    private Dictionary<string, string> _settings = new(0);

    public SettingsManager(IDatabase database, ILogger<SettingsManager> logger)
    {
        _database = database;
        _logger = logger;
    }

    public async Task Reload()
    {
        while (true) {
            var forgets = _forgets;
            using var connection = _database.Connection();
            var settings = (await connection.QueryAsync<(string, string)>("SELECT `key`, `value` FROM `server_settings`")).ToDictionary(x => x.Item1, x => x.Item2);

            lock (_ensureLock) {
                // The rows that were read may hold keys that were deleted since then.
                if (forgets == _forgets) {
                    _settings = settings;

                    break;
                }
            }
        }

        _logger.LogInformation("Loaded " + _settings.Count + " server settings.");
        Reloaded?.Invoke();
    }

    public event Action? Reloaded;

    public string Ensure(string key, string defaultValue)
    {
        if (_settings.TryGetValue(key, out var stored)) {
            return stored;
        }

        using (var connection = _database.Connection()) {
            connection.Execute("INSERT IGNORE INTO `server_settings` (`key`, `value`) VALUES (@key, @value)", new { key, value = defaultValue });
            stored = connection.QuerySingle<string>("SELECT `value` FROM `server_settings` WHERE `key` = @key", new { key });
        }

        lock (_ensureLock) {
            _settings = new(_settings) { [key] = stored };
        }

        return stored;
    }

    public void Forget(IReadOnlyCollection<string> keys)
    {
        lock (_ensureLock) {
            _forgets++;
            _settings = _settings.Where(setting => !keys.Contains(setting.Key)).ToDictionary();
        }
    }

    public string TryGetValue(string value) => TryGetValue(value, "0");

    public string TryGetValue(string value, string defaultValue) => _settings.TryGetValue(value, out var setting) ? setting : defaultValue;
    public string? GetOptionalValue(string key) => _settings.GetValueOrDefault(key);
}
