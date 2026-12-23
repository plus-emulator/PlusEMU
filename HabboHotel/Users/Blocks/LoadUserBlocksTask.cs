using Plus.HabboHotel.Users.UserData;

namespace Plus.HabboHotel.Users.Blocks;

internal sealed class LoadUserBlocksTask(IPlayerBlockStore store) : IUserDataLoadingTask
{
    public async Task Load(Habbo habbo) => habbo.Blocks = await store.Load(habbo.Id);
}
