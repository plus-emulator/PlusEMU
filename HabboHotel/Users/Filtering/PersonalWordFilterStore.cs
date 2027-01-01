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
    public async Task<IReadOnlyList<string>> Load(int userId)
    {
        using var connection = database.Connection();

        return (await connection.QueryAsync<string>("SELECT word FROM user_word_filter WHERE user_id = @userId ORDER BY word", new { userId })).AsList();
    }

    public async Task<bool> Add(int userId, string word)
    {
        using var connection = database.Connection();

        return await connection.ExecuteAsync("INSERT IGNORE INTO user_word_filter (user_id, word) VALUES (@userId, @word)", new { userId, word }) > 0;
    }

    public async Task<bool> Remove(int userId, string word)
    {
        using var connection = database.Connection();

        return await connection.ExecuteAsync("DELETE FROM user_word_filter WHERE user_id = @userId AND word = @word", new { userId, word }) > 0;
    }
}
