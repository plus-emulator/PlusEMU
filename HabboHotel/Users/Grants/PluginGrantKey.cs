using System.Data;
using Dapper;
using MySqlConnector;

namespace Plus.HabboHotel.Users.Grants;

public sealed record PluginGrantKey(string PluginId, byte[] Hash, string Text, bool KeepForever, DateTime CreatedAt)
{
    internal sealed class Duplicate : Exception;

    internal void Claim(IDbTransaction transaction)
    {
        try {
            transaction.Connection!.Execute("""
                INSERT INTO plugin_once_keys (plugin_id, key_hash, key_text, keep_forever, created_at)
                VALUES (@PluginId, @Hash, @Text, @KeepForever, @CreatedAt)
                """, this, transaction);
        }
        catch (MySqlException error) when (error.ErrorCode == MySqlErrorCode.DuplicateKeyEntry) {
            throw new Duplicate();
        }
    }
}
