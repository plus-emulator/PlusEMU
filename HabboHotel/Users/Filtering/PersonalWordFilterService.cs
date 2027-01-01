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
    public void Show(GameClient session) => session.Send(new CustomFilterResultComposer(session.GetHabbo().WordFilter.Words));

    public async Task Add(GameClient session, string word)
    {
        var habbo = session.GetHabbo();
        using var held = await accounts.EnterAsync(habbo.Id);
        var filter = habbo.WordFilter;

        if (filter.Contains(word)) {
            return;
        }

        if (StringCharFilter.Escape(word) != word || word.Length is < PersonalWordFilter.MinWordLength or > PersonalWordFilter.MaxWordLength ||
            !filter.HasRoomFor(word)) {
            session.Send(new ModifyCustomFilterResultComposer(CustomFilterChange.Refused, word));

            return;
        }

        if (!await store.Add(habbo.Id, word)) {
            return;
        }

        filter.Add(word);
        session.Send(new ModifyCustomFilterResultComposer(CustomFilterChange.Added, word));
    }

    public async Task Remove(GameClient session, string word)
    {
        var habbo = session.GetHabbo();
        using var held = await accounts.EnterAsync(habbo.Id);

        if (!habbo.WordFilter.Contains(word) || !await store.Remove(habbo.Id, word)) {
            return;
        }

        habbo.WordFilter.Remove(word);
        session.Send(new ModifyCustomFilterResultComposer(CustomFilterChange.Removed, word));
    }
}
