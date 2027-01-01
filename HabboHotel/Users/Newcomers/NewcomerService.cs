using Microsoft.Extensions.Logging;
using Plus.Core.Settings;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Users.Authentication;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Users.Newcomers;

[Singleton]
public interface INewcomerService
{
    /// <summary>The screens the client opens before the hotel.</summary>
    IReadOnlyList<LoginAction> LoginActions(Habbo habbo);

    NoobnessLevel LevelOf(Habbo habbo);

    bool IsFirstLoginOfDay(Habbo habbo);

    /// <summary>Ends the name and looks step, after the player took a name.</summary>
    void FinishStyle(Habbo habbo);

    Task SelectRoom(GameClient session, string type);
}

public sealed class NewcomerService(INewcomerStore store, IRoomManager rooms, IRoomDataLoader roomData, IItemDataManager items, ISettingsManager settings,
    IAccountSessionGate accounts, TimeProvider clock, ILogger<NewcomerService> logger) : INewcomerService
{
    private readonly object[] _services = [store, rooms, roomData, items, settings, accounts, clock, logger];

    public IReadOnlyList<LoginAction> LoginActions(Habbo habbo) => throw new NotImplementedException();
    public NoobnessLevel LevelOf(Habbo habbo) => throw new NotImplementedException();
    public bool IsFirstLoginOfDay(Habbo habbo) => throw new NotImplementedException();
    public void FinishStyle(Habbo habbo) => throw new NotImplementedException();
    public Task SelectRoom(GameClient session, string type) => throw new NotImplementedException();
}
