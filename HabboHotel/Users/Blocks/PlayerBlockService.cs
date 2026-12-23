using Plus.Communication.Packets.Outgoing.Users;
using Plus.HabboHotel.Friends;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Users.Authentication;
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

public sealed class PlayerBlockService(IPlayerBlockStore store, IAccountSessionGate accounts, IGameClientManager clients, IMessengerFriendMutationService friends,
    IAccessControl access) : IPlayerBlockService
{
    /// <summary>The most users that one user can block.</summary>
    internal const int MostBlocked = 1000;

    public Task SendBlockList(GameClient session)
    {
        session.Send(new BlockListComposer([.. session.GetHabbo().Blocks.Blocked.Order()]));

        return Task.CompletedTask;
    }

    public async Task Block(GameClient session, int userId)
    {
        if (await Change(session, userId, BlockUpdate.Blocked)) {
            await friends.RemoveFriendsAsync(session.GetHabbo(), [userId]);
        }
    }

    public Task Unblock(GameClient session, int userId) => Change(session, userId, BlockUpdate.Unblocked);

    // A login holds the gate from loading its blocks until its session is registered, so it cannot miss this change.
    private async Task<bool> Change(GameClient session, int userId, BlockUpdate update)
    {
        var habbo = session.GetHabbo();
        var blocked = update == BlockUpdate.Blocked;

        if (userId == habbo.Id) {
            return false;
        }

        using var held = await accounts.EnterManyAsync([habbo.Id, userId]);

        if (habbo.Blocks.Blocked.Contains(userId) == blocked || blocked && !CanBlock(habbo, userId)) {
            return false;
        }

        if (!await store.SetBlocked(habbo.Id, userId, blocked)) {
            return false;
        }

        habbo.Blocks.SetBlocked(userId, blocked);
        clients.GetClientByUserId(userId)?.GetHabbo()?.Blocks.SetBlockedBy(habbo.Id, blocked);
        session.Send(new BlockUserUpdateComposer(update, userId));

        return true;
    }

    private bool CanBlock(Habbo habbo, int userId) =>
        habbo.Blocks.Blocked.Count < MostBlocked && !access.Can(userId, PermissionKeys.ModerationTool);
}
