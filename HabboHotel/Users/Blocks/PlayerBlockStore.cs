using Dapper;
using Plus.Database;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Users.Blocks;

[Singleton]
public interface IPlayerBlockStore
{
    Task<IReadOnlyList<int>> GetBlocked(int userId);

    /// <summary>False when the user to block does not exist.</summary>
    Task<bool> SetBlocked(int userId, int blockedId, bool blocked);
}

public sealed class PlayerBlockStore(IDatabase database) : IPlayerBlockStore
{
    public async Task<IReadOnlyList<int>> GetBlocked(int userId)
    {
        using var connection = database.Connection();

        return (await connection.QueryAsync<int>("SELECT blocked_id FROM user_blocks WHERE user_id = @userId", new { userId })).ToList();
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
