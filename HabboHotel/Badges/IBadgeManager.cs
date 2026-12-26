using System.Data;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.Badges;

namespace Plus.HabboHotel.Badges;

public interface IBadgeManager
{
    Task Init();
    Task GiveBadge(Habbo habbo, string code);

    // Returns the badge code as stored, or null if no badge was granted.
    string? StoreBadge(IDbConnection connection, IDbTransaction transaction, Habbo habbo, string code);

    // Adds a stored badge to the loaded inventory and tells the client.
    void PublishBadge(Habbo habbo, string code);

    Task RemoveBadge(Habbo habbo, string badge);
    BadgeReplacement? PrepareReplacement(Habbo habbo, string? previous, string code);
    Task<List<Badge>> LoadBadgesForHabbo(int userId);
    IReadOnlyDictionary<string, BadgeDefinition> Badges { get; }
}
