using Dapper;
using Plus.Database;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Users.Filtering;

[Singleton]
public interface IPersonalWordFilterStore
{
    Task<IReadOnlyList<string>> Load(int userId);
    Task<bool> Add(int userId, string word);
    Task<bool> Remove(int userId, string word);
}

public sealed class PersonalWordFilterStore(IDatabase database) : IPersonalWordFilterStore
{
    public Task<IReadOnlyList<string>> Load(int userId) => throw new NotImplementedException();
    public Task<bool> Add(int userId, string word) => throw new NotImplementedException();
    public Task<bool> Remove(int userId, string word) => throw new NotImplementedException();
}
