using System.Collections.Immutable;
using Plus.Communication.Packets.Outgoing.Moderation;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Moderation.Sanctions;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Users;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Moderation;

public sealed record UserClassification(int UserId, string Username, string Class);

/// <summary>Shows staff which players are staff, new or under a sanction.</summary>
[Singleton]
public interface IUserClassificationService
{
    /// <summary>The players in the room of the staff member. An empty class asks for everybody.</summary>
    void ShowRoom(GameClient session, string wantedClass);

    /// <summary>All players who are online.</summary>
    void ShowHotel(GameClient session, string wantedClass);
}

public sealed class UserClassificationService(IPlayerSanctionStore sanctions, IGameClientManager clients, TimeProvider clock) : IUserClassificationService
{
    private const string Regular = "regular";
    private static readonly TimeSpan NewAccount = TimeSpan.FromDays(7);

    public void ShowRoom(GameClient session, string wantedClass) =>
        Show(session, wantedClass, () => session.GetHabbo().CurrentRoom?.GetRoomUserManager().GetRoomUsers().Select(user => user.GetClient()?.GetHabbo()) ?? []);

    public void ShowHotel(GameClient session, string wantedClass) =>
        Show(session, wantedClass, () => clients.GetClients.Select(client => client.GetHabbo()));

    private void Show(GameClient session, string wantedClass, Func<IEnumerable<Habbo?>> players)
    {
        if (!session.GetHabbo().Access.Can(PermissionKeys.ModerationTool)) {
            return;
        }

        var now = clock.GetUtcNow();
        var wanted = wantedClass.Trim();
        Habbo[] shown = [.. players().OfType<Habbo>().DistinctBy(habbo => habbo.Id)];
        var sanctioned = sanctions.PlayersOnProbation([.. shown.Select(habbo => habbo.Id)], now);
        session.Send(new UserClassificationComposer([.. shown
            .Select(habbo => (Habbo: habbo, Classes: Classify(habbo, sanctioned.Contains(habbo.Id), now)))
            .Where(player => wanted.Length == 0 || player.Classes.Contains(wanted, StringComparer.OrdinalIgnoreCase))
            .OrderBy(player => player.Habbo.Username, StringComparer.OrdinalIgnoreCase)
            .Select(player => new UserClassification(player.Habbo.Id, player.Habbo.Username, string.Join(", ", player.Classes)))]));
    }

    private ImmutableArray<string> Classify(Habbo habbo, bool isSanctioned, DateTimeOffset now)
    {
        var classes = ImmutableArray.CreateBuilder<string>();

        if (habbo.Access.Can(PermissionKeys.ModerationTool)) {
            classes.Add("staff");
        }

        if (habbo.AccountCreatedAt is { } createdAt && now - createdAt < NewAccount) {
            classes.Add("new");
        }

        if (habbo.TimeMuted > 0) {
            classes.Add("muted");
        }

        if (habbo.TradingLockExpiresAt > now) {
            classes.Add("trade_locked");
        }

        if (isSanctioned) {
            classes.Add("sanctioned");
        }

        return classes.Count == 0 ? [Regular] : classes.ToImmutable();
    }
}
