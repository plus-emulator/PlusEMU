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
    public Task<IReadOnlyList<int>> GetBlocked(int userId) => throw new NotImplementedException();

    public Task<bool> SetBlocked(int userId, int blockedId, bool blocked) => throw new NotImplementedException();
}
