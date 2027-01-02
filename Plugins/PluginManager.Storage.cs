using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Plus.Plugin.Protocol;
using Plus.Plugins.Storage;

namespace Plus.Plugins;

internal sealed partial class PluginManager
{
    private const int MostBytesOfOneSave = 64 * 1024 * 1024;
    private const int SlowTableChangeSeconds = 10;

    /// <summary>The plugin process reads frames of at most 4 MB, so a query answer stays well below that.</summary>
    private const int MostQueryBytes = 1024 * 1024;

    /// <summary>Runs a storage call of a plugin and returns the bytes of the answer.</summary>
    private async Task<byte[]> StorageCallAsync(Group group, Entry member, Call call)
    {
        if (_environment.Storage is not { } storage) {
            throw new PluginStorageException("This hotel has no storage for plugins.");
        }

        var plugin = member.Manifest.Id;

        switch (call.Kind) {
            case CallKind.StorageDeclare:
                await DeclareAsync(storage, group, member, WireCodec.Decode<TableList>(call.Body).Tables);

                return [];
            case CallKind.StorageQuery:
                var answer = WireCodec.Encode(await storage.QueryAsync(plugin, WireCodec.Decode<TableQuery>(call.Body)));

                return answer.Length <= MostQueryBytes ? answer : throw new PluginStorageException("The rows of this query are larger than 1 MB. Ask for fewer rows.");
            case CallKind.StorageBegin:
                return WireCodec.Encode(new TransactionRef(await storage.BeginAsync(plugin)));
            case CallKind.StorageCommit:
                await storage.CommitAsync(plugin, WireCodec.Decode<TransactionRef>(call.Body).Transaction);

                return [];
            case CallKind.StorageRollback:
                await storage.RollbackAsync(plugin, WireCodec.Decode<TransactionRef>(call.Body).Transaction);

                return [];
            default:
                return await SaveAsync(storage, group, member, WireCodec.Decode<PlayerDataSave>(call.Body), call.Body.Length);
        }
    }

    /// <summary>
    /// Takes one part of a save of player data. The rows of all parts are stored when the last part arrives,
    /// in one transaction with the number of the last event that they include.
    /// </summary>
    private async Task<byte[]> SaveAsync(IPluginStorage storage, Group group, Entry member, PlayerDataSave part, int bytes)
    {
        PlayerDataRow[] rows;

        lock (member.EventGate) {
            // A part of an older save must not throw away the parts of a newer one that arrive now.
            if (member.SaveOf.Group == group && part.Save < member.SaveOf.Number) {
                throw new PluginStorageException("This save is older than the save that arrives now. It was not stored.");
            }

            if (member.SaveOf != (group, part.Save)) {
                member.SaveOf = (group, part.Save);
                member.SaveRows = [];
                member.SaveBytes = 0;
            }

            member.SaveBytes += bytes;

            if (member.SaveBytes > MostBytesOfOneSave) {
                member.SaveOf = default;
                member.SaveRows = [];

                throw new PluginStorageException($"One save of player data can hold {MostBytesOfOneSave / (1024 * 1024)} MB at most.");
            }

            member.SaveRows.AddRange(part.Rows);

            if (!part.Last) {
                return [];
            }

            if (part.Whole && member.EventsSent > 0 && part.LastEvent < member.SentEvent) {
                throw new PluginStorageException("The save does not include the last event that the plugin got.");
            }

            if (part.LastEvent > (member.EventsSent > 0 ? member.SentEvent : member.StoredEvent)) {
                throw new PluginStorageException("The save names an event that the plugin did not get.");
            }

            rows = member.SaveRows.ToArray();
            member.SaveOf = default;
            member.SaveRows = [];
        }

        // Saves and row reads of one plugin run one after the other.
        await member.DataGate.WaitAsync();

        try {
            // A save of a process that is gone, or one that the plugin made before a save that is stored, holds older rows.
            if (member.Group != group || group.HasEnded || member.LastSave.Group == group && part.Save <= member.LastSave.Number) {
                throw new PluginStorageException("This save is older than what the plugin has now. It was not stored.");
            }

            var refused = await storage.SavePlayerDataAsync(member.Manifest.Id, part.LastEvent, rows, part.TooLarge, part.Whole);
            member.LastSave = (group, part.Save);
            Saved(member, part, refused);

            return WireCodec.Encode(new SaveResult(refused));
        }
        finally {
            member.DataGate.Release();
        }
    }

    private async Task DeclareAsync(IPluginStorage storage, Group group, Entry member, TableSchema[] tables)
    {
        var plugin = member.Manifest.Id;

        // A save of the process before this one may still be on its way. It is stored before the rows are read here.
        await member.DataGate.WaitAsync();

        try {
            // A process that ended while it waited must not change what the next process declared.
            if (member.Group != group || group.HasEnded) {
                throw new PluginStorageException("The plugin process has ended.");
            }

            var started = Stopwatch.GetTimestamp();
            await storage.DeclareAsync(plugin, tables);

            if (Stopwatch.GetElapsedTime(started).TotalSeconds >= SlowTableChangeSeconds) {
                _logger.LogWarning("The tables of the plugin {Plugin} took {Seconds:0} seconds to change. If the plugin did not start in time, start it again: the change is done",
                    plugin, Stopwatch.GetElapsedTime(started).TotalSeconds);
            }

            var last = await storage.LastEventAsync(plugin);
            var saved = await storage.SavedEventAsync(plugin);
            var hasPlayerData = tables.Any(table => table.PlayerData);

            // The process can also end while the tables change. A plugin gets its next process under this lock.
            lock (_lock) {
                if (member.Group != group || group.HasEnded) {
                    throw new PluginStorageException("The plugin process has ended.");
                }

                lock (member.EventGate) {
                    member.Tables = tables;
                    member.HasPlayerData = hasPlayerData;

                    // Event numbers go on from the last save, also after a restart of the emulator.
                    member.Sequence = Math.Max(member.Sequence, last);
                    member.StoredEvent = last;
                    member.History.NoteSaved(saved);
                }

                // The plugin hears of every login and logout, so the rows of a player are loaded and saved at the right time.
                if (hasPlayerData) {
                    member.EventsThisRun.Add(PluginEventType.PlayerLoggedIn);
                    member.EventsThisRun.Add(PluginEventType.PlayerLoggedOut);
                }
            }

            if (!hasPlayerData) {
                return;
            }

            PlayerSnapshot[] online = [];
            _environment.WithOnlinePlayers(players => online = players.ToArray());
            var rows = await ReadRowsAsync(member, online.Select(player => player.Id).ToList())
                ?? throw new PluginStorageException("The storage could not load the player data.");

            // The rows go before the answer to the call, so the plugin has them when it starts.
            lock (member.EventGate) {
                if (member.Group == group && !group.HasEnded) {
                    SendRows(member, group.Connection, 0, rows);
                }
            }
        }
        finally {
            member.DataGate.Release();
        }
    }

    /// <summary>Reads the number of the last save of each plugin that no process has told it for, so the status has it for a plugin that is off.</summary>
    private async Task ReadSavedEventsAsync()
    {
        if (_environment.Storage is not { } storage) {
            return;
        }

        List<(string Id, History History)> unknown;

        lock (_lock) {
            unknown = _entries.Where(entry => !entry.Value.History.SavedEventIsKnown).Select(entry => (entry.Key, entry.Value.History)).ToList();
        }

        foreach (var (id, history) in unknown) {
            try {
                history.NoteSaved(await storage.SavedEventAsync(id));
            }
            catch (Exception e) {
                // The other reads would most likely fail too, and a start waits for this.
                _logger.LogError(e, "The last saved event of the plugin {Plugin} could not be read", id);

                return;
            }
        }
    }

    /// <summary>Runs off the manager's lock, because a room pass may wait for a room that waits for the manager.</summary>
    private void RemoveTemporaryAvatars(Entry member)
    {
        var pluginId = member.Manifest.Id;

        _ = Task.Run(async () =>
        {
            try {
                await _environment.RemoveAllTemporaryAvatarsAsync(pluginId);
            }
            catch (Exception e) {
                _logger.LogError(e, "The temporary avatars of the plugin {Plugin} could not be removed", pluginId);
            }
        });
    }

    /// <summary>The process of a plugin is gone: events wait, its temporary avatars leave, and what it left open in the database is rolled back.</summary>
    private void ProcessGone(Entry member)
    {
        PauseEvents(member);

        lock (member.EventGate) {
            member.SaveOf = default;
            member.SaveRows = [];
        }

        RemoveTemporaryAvatars(member);

        try {
            _environment.Storage?.Abandon(member.Manifest.Id);
        }
        catch (Exception e) {
            _logger.LogError(e, "The open transactions of the plugin {Plugin} could not be rolled back", member.Manifest.Id);
        }
    }
}
