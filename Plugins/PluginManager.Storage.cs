using Microsoft.Extensions.Logging;
using Plus.Plugin.Protocol;
using Plus.Plugins.Storage;

namespace Plus.Plugins;

internal sealed partial class PluginManager
{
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
                return WireCodec.Encode(await storage.QueryAsync(plugin, WireCodec.Decode<TableQuery>(call.Body)));
            case CallKind.StorageBegin:
                return WireCodec.Encode(new TransactionRef(await storage.BeginAsync(plugin)));
            case CallKind.StorageCommit:
                await storage.CommitAsync(plugin, WireCodec.Decode<TransactionRef>(call.Body).Transaction);

                return [];
            case CallKind.StorageRollback:
                await storage.RollbackAsync(plugin, WireCodec.Decode<TransactionRef>(call.Body).Transaction);

                return [];
            default:
                var save = WireCodec.Decode<PlayerDataSave>(call.Body);
                await storage.SavePlayerDataAsync(plugin, save.LastEvent, save.Rows);
                Saved(member, save.LastEvent);

                return [];
        }
    }

    private async Task DeclareAsync(IPluginStorage storage, Group group, Entry member, TableSchema[] tables)
    {
        var plugin = member.Manifest.Id;
        await storage.DeclareAsync(plugin, tables);
        var saved = await storage.LastEventAsync(plugin);
        var hasPlayerData = tables.Any(table => table.PlayerData);

        lock (member.EventGate) {
            member.Tables = tables;
            member.HasPlayerData = hasPlayerData;

            // Event numbers go on from the last save, also after a restart of the emulator.
            if (member.Sequence < saved) {
                member.Sequence = saved;
            }
        }

        if (!hasPlayerData) {
            return;
        }

        // The plugin hears of every login and logout, so the rows of a player are loaded and saved at the right time.
        member.EventsThisRun.Add(PluginEventType.PlayerLoggedIn);
        member.EventsThisRun.Add(PluginEventType.PlayerLoggedOut);
        PlayerSnapshot[] online = [];
        _environment.WithOnlinePlayers(players => online = players.ToArray());
        var rows = await ReadRowsAsync(member, online.Select(player => player.Id).ToList());

        // The rows go before the answer to the call, so the plugin has them when it starts.
        if (rows.Length > 0) {
            group.Connection.Send(new PlayerData(member.Index, 0, rows));
        }
    }

    /// <summary>The process of a plugin is gone: events wait, and what the plugin left open in the database is rolled back.</summary>
    private void ProcessGone(Entry member)
    {
        PauseEvents(member);

        try {
            _environment.Storage?.Abandon(member.Manifest.Id);
        }
        catch (Exception e) {
            _logger.LogError(e, "The open transactions of the plugin {Plugin} could not be rolled back", member.Manifest.Id);
        }
    }
}
