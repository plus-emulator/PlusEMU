using Plus.HabboHotel.GameClients;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Users.Newcomers.Gifts;

[Singleton]
public interface INewcomerGiftService
{
    /// <summary>The open gift steps of a day, without the gifts this hotel cannot hand over.</summary>
    IReadOnlyList<NewcomerGiftStep> Open(Habbo habbo, int day);

    /// <summary>Opens the gift window. The player can only take what was offered.</summary>
    void Offer(GameClient session, IReadOnlyList<NewcomerGiftStep> steps);

    /// <summary>Hands over the picked gifts. A step that was not offered or was taken before is ignored.</summary>
    Task Take(GameClient session, IReadOnlyList<NewcomerGiftChoice> choices);
}

public sealed class NewcomerGiftService : INewcomerGiftService
{
    public IReadOnlyList<NewcomerGiftStep> Open(Habbo habbo, int day) => throw new NotImplementedException();

    public void Offer(GameClient session, IReadOnlyList<NewcomerGiftStep> steps) => throw new NotImplementedException();

    public Task Take(GameClient session, IReadOnlyList<NewcomerGiftChoice> choices) => throw new NotImplementedException();
}
