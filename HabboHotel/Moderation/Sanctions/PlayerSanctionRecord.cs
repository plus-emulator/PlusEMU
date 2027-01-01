using System.Globalization;
using Plus.Core.Settings;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Moderation.Sanctions;

/// <summary>What the hotel remembers of the sanctions of a player, and the measure that comes next.</summary>
[Singleton]
public interface IPlayerSanctionRecord
{
    int ProbationDays { get; }
    void Add(int userId, SanctionStep step, string reason, string addedBy);
    IReadOnlyList<PlayerSanction> OnProbation(int userId);
    SanctionStep Next(int userId, SanctionStep topic);
}

public sealed class PlayerSanctionRecord(IPlayerSanctionStore store, ISettingsManager settings, TimeProvider clock) : IPlayerSanctionRecord
{
    public int ProbationDays => throw new NotImplementedException();
    public void Add(int userId, SanctionStep step, string reason, string addedBy) => throw new NotImplementedException();
    public IReadOnlyList<PlayerSanction> OnProbation(int userId) => throw new NotImplementedException();
    public SanctionStep Next(int userId, SanctionStep topic) => throw new NotImplementedException();
}
