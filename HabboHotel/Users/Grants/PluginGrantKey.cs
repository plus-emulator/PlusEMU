using System.Data;
using Dapper;

namespace Plus.HabboHotel.Users.Grants;

public sealed record PluginGrantKey(string PluginId, byte[] Hash, string Text, bool KeepForever, DateTime CreatedAt)
{
    internal sealed class ClaimFailed(Exception cause) : Exception("Could not claim the plugin key.", cause);

    internal void Claim(IDbTransaction transaction)
    {
        try {
            transaction.Connection!.Execute("""
                INSERT INTO plugin_once_keys (plugin_id, key_hash, key_text, keep_forever, created_at)
                VALUES (@PluginId, @Hash, @Text, @KeepForever, @CreatedAt)
                """, this, transaction);
        }
        catch (Exception error) {
            throw new ClaimFailed(error);
        }
    }
}
