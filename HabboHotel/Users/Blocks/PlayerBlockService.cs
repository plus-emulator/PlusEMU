using Plus.Communication.Packets.Outgoing.Users;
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
    public async Task SendBlockList(GameClient session) =>
        session.Send(new BlockListComposer(await store.GetBlocked(session.GetHabbo().Id)));

    public Task Block(GameClient session, int userId) => Change(session, userId, BlockUpdate.Blocked);

    public Task Unblock(GameClient session, int userId) => Change(session, userId, BlockUpdate.Unblocked);

    private async Task Change(GameClient session, int userId, BlockUpdate update)
    {
        var habboId = session.GetHabbo().Id;

        if (userId == habboId || !await store.SetBlocked(habboId, userId, update == BlockUpdate.Blocked)) {
            return;
        }

        session.Send(new BlockUserUpdateComposer(update, userId));
    }
}
