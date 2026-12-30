using System.Data;
using Dapper;
using Plus.Database;

namespace Plus.HabboHotel.Users.Collectibles;

internal sealed record WardrobeEntry(int Id, string Figure, string Gender, string ContractKey);

internal sealed class NftWardrobeStore(IDatabase database) : IDisposable
{
    private readonly IDbConnection _connection = database.Connection();

    internal Task<IEnumerable<WardrobeEntry>> List(int userId) =>
        _connection.QueryAsync<WardrobeEntry>(
            "SELECT id, figure, gender, contract_key AS ContractKey FROM user_nft_wardrobe WHERE user_id = @userId ORDER BY id",
            new { userId });

    internal Task<int> Give(int userId, string figure, string gender, string contractKey) =>
        _connection.ExecuteScalarAsync<int>(
            "INSERT INTO user_nft_wardrobe (user_id, figure, gender, contract_key) VALUES (@userId, @figure, @gender, @contractKey); SELECT LAST_INSERT_ID()",
            new { userId, figure, gender, contractKey });

    internal async Task<WardrobeEntry?> Wear(int userId, int nftId)
    {
        _connection.Open();
        using var transaction = _connection.BeginTransaction();
        var collectible = await _connection.QuerySingleOrDefaultAsync<WardrobeEntry>(
            "SELECT id, figure, gender, contract_key AS ContractKey FROM user_nft_wardrobe WHERE id = @nftId AND user_id = @userId",
            new { nftId, userId }, transaction);

        if (collectible == null) {
            return null;
        }

        if (await Worn(userId, transaction) == null) {
            await _connection.ExecuteAsync("""
                INSERT INTO user_nft_outfits (user_id, nft_id, fallback_figure, fallback_gender)
                SELECT id, @nftId, COALESCE(look, ''), COALESCE(gender, 'M') FROM users WHERE id = @userId
                ON DUPLICATE KEY UPDATE nft_id = VALUES(nft_id), fallback_figure = VALUES(fallback_figure), fallback_gender = VALUES(fallback_gender)
                """, new { nftId, userId }, transaction);
        }
        else {
            await _connection.ExecuteAsync("UPDATE user_nft_outfits SET nft_id = @nftId WHERE user_id = @userId", new { nftId, userId }, transaction);
        }

        await _connection.ExecuteAsync("UPDATE users SET look = @figure, gender = @gender WHERE id = @userId",
            new { collectible.Figure, collectible.Gender, userId }, transaction);
        transaction.Commit();

        return collectible;
    }

    // Changing the saved look takes the collectible off.
    internal Task<WornCollectible?> Worn(int userId, IDbTransaction? transaction = null) =>
        _connection.QuerySingleOrDefaultAsync<WornCollectible?>("""
            SELECT CAST(o.nft_id AS CHAR) AS TokenId, o.fallback_figure AS FallbackFigure, o.fallback_gender AS FallbackGender
            FROM user_nft_outfits o
            JOIN user_nft_wardrobe w ON w.id = o.nft_id
            JOIN users u ON u.id = o.user_id
            WHERE o.user_id = @userId AND u.look = w.figure
            """, new { userId }, transaction);

    public void Dispose() => _connection.Dispose();
}
