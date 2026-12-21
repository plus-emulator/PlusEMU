using Plus.HabboHotel.GameClients;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Users.Blocks;

public enum BlockUpdate
{
    Unblocked = 0,
    Blocked = 1
}

[Singleton]
public interface IPlayerBlockService
{
    Task SendBlockList(GameClient session);
    Task Block(GameClient session, int userId);
    Task Unblock(GameClient session, int userId);
}

public sealed class PlayerBlockService(IPlayerBlockStore store) : IPlayerBlockService
{
    public Task SendBlockList(GameClient session) => throw new NotImplementedException();

    public Task Block(GameClient session, int userId) => throw new NotImplementedException();

    public Task Unblock(GameClient session, int userId) => throw new NotImplementedException();
}
