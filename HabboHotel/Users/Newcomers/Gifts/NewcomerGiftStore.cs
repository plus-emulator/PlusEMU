using Plus.Database;
using Plus.HabboHotel.Items;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Users.Newcomers.Gifts;

[Singleton]
public interface INewcomerGiftStore
{
    /// <summary>The steps of a day whose gift this player did not take yet.</summary>
    IReadOnlyList<NewcomerGiftStep> Open(int userId, int day);

    /// <summary>Hands over a gift and closes its step, all or nothing. Null when the step was closed already.</summary>
    NewcomerGrant? Claim(NewcomerGiftOrder order);
}

public sealed class NewcomerGiftStore(IDatabase database, IItemFactory items) : INewcomerGiftStore
{
    public IReadOnlyList<NewcomerGiftStep> Open(int userId, int day) => throw new NotImplementedException();

    public NewcomerGrant? Claim(NewcomerGiftOrder order) => throw new NotImplementedException();
}
