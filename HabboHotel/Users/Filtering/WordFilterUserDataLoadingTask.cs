using Plus.HabboHotel.Users.UserData;

namespace Plus.HabboHotel.Users.Filtering;

internal sealed class WordFilterUserDataLoadingTask(IPersonalWordFilterStore store) : IUserDataLoadingTask
{
    public async Task Load(Habbo habbo) => habbo.WordFilter = new(await store.Load(habbo.Id));
}
