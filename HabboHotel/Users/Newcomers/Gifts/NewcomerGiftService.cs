using Microsoft.Extensions.Logging;
using Plus.HabboHotel.Badges;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Users.Authentication;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Users.Newcomers.Gifts;

[Singleton]
public interface INewcomerGiftService
{
    /// <summary>The open gift steps of a day, without the gifts this hotel cannot hand over.</summary>
    IReadOnlyList<NewcomerGiftStep> Open(Habbo habbo, int day);

    /// <summary>Lets the player take a gift of these steps, in the gift window or in the menu of the guide. Only what was offered can be taken.</summary>
    void Offer(GameClient session, IReadOnlyList<NewcomerGiftStep> steps, bool inWindow = true);

    /// <summary>Hands over the picked gifts. A step that was not offered or was taken before is ignored.</summary>
    Task Take(GameClient session, IReadOnlyList<NewcomerGiftChoice> choices);
}

public sealed class NewcomerGiftService(INewcomerGiftStore store, IItemDataManager items, IBadgeManager badges, IAccessControl permissions,
    IAccountSessionGate accounts, TimeProvider clock, ILogger<NewcomerGiftService> logger) : INewcomerGiftService
{
    public IReadOnlyList<NewcomerGiftStep> Open(Habbo habbo, int day) => throw new NotImplementedException();

    public void Offer(GameClient session, IReadOnlyList<NewcomerGiftStep> steps, bool inWindow = true) => throw new NotImplementedException();

    public Task Take(GameClient session, IReadOnlyList<NewcomerGiftChoice> choices) => throw new NotImplementedException();
}
