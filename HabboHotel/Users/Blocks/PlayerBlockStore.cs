using Dapper;
using Plus.Database;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Users.Blocks;

[Singleton]
public interface IPlayerBlockStore
{
    Task<PlayerBlocks> Load(int userId);

    Task<bool> Exists(int userId);

    /// <summary>False when the user to block does not exist.</summary>
    Task<bool> SetBlocked(int userId, int blockedId, bool blocked);
}

public sealed class PlayerBlockStore(IDatabase database) : IPlayerBlockStore
{
    public async Task<PlayerBlocks> Load(int userId)
    {
        using var connection = database.Connection();
        var blocks = (await connection.QueryAsync<(int UserId, int BlockedId)>(
            "SELECT user_id, blocked_id FROM user_blocks WHERE user_id = @userId UNION SELECT user_id, blocked_id FROM user_blocks WHERE blocked_id = @userId",
            new { userId })).ToLookup(block => block.UserId == userId);

        return new(blocks[true].Select(block => block.BlockedId), blocks[false].Select(block => block.UserId));
    }

    public async Task<bool> Exists(int userId)
    {
        using var connection = database.Connection();

        return await connection.ExecuteScalarAsync<bool>("SELECT EXISTS(SELECT 1 FROM users WHERE id = @userId)", new { userId });
    }

    public async Task<bool> SetBlocked(int userId, int blockedId, bool blocked)
    {
        using var connection = database.Connection();

        if (!blocked) {
            await connection.ExecuteAsync("DELETE FROM user_blocks WHERE user_id = @userId AND blocked_id = @blockedId", new { userId, blockedId });

            return true;
        }

        if (!await connection.ExecuteScalarAsync<bool>("SELECT EXISTS(SELECT 1 FROM users WHERE id = @blockedId)", new { blockedId })) {
            return false;
        }

        await connection.ExecuteAsync("INSERT IGNORE INTO user_blocks (user_id, blocked_id) VALUES (@userId, @blockedId)", new { userId, blockedId });

        return true;
    }
}
