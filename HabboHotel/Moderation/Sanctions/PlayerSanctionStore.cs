using Dapper;
using Plus.Database;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Moderation.Sanctions;

public sealed record PlayerSanction(SanctionStep Step, string Reason, string AddedBy, DateTimeOffset CreatedAt, DateTimeOffset ProbationEndsAt);

[Singleton]
public interface IPlayerSanctionStore
{
    void Add(int userId, PlayerSanction sanction);

    /// <summary>The sanctions whose probation still runs, newest first.</summary>
    IReadOnlyList<PlayerSanction> OnProbation(int userId, DateTimeOffset now);
}

public sealed class PlayerSanctionStore(IDatabase database) : IPlayerSanctionStore
{
    public void Add(int userId, PlayerSanction sanction) => throw new NotImplementedException();
    public IReadOnlyList<PlayerSanction> OnProbation(int userId, DateTimeOffset now) => throw new NotImplementedException();
}
