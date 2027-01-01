using Plus.Communication.Packets.Outgoing.Users;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Users.Authentication;
using Plus.Utilities;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Users.Filtering;

[Singleton]
public interface IPersonalWordFilterService
{
    void Show(GameClient session);
    Task Add(GameClient session, string word);
    Task Remove(GameClient session, string word);
}

public sealed class PersonalWordFilterService(IPersonalWordFilterStore store, IAccountSessionGate accounts) : IPersonalWordFilterService
{
    public void Show(GameClient session) => throw new NotImplementedException();
    public Task Add(GameClient session, string word) => throw new NotImplementedException();
    public Task Remove(GameClient session, string word) => throw new NotImplementedException();
}
