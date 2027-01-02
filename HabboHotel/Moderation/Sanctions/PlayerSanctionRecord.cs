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

    /// <summary>Forgets the newest sanction of the kind, because staff took it back.</summary>
    void End(int userId, SanctionKind kind);
}

public sealed class PlayerSanctionRecord(IPlayerSanctionStore store, ISettingsManager settings, TimeProvider clock) : IPlayerSanctionRecord
{
    private const int DefaultProbationDays = 30;
    private const int ReasonLength = 500;

    public int ProbationDays =>
        int.TryParse(settings.TryGetValue("moderation.sanction.probation_days"), NumberStyles.None, CultureInfo.InvariantCulture, out var days) ? days : DefaultProbationDays;

    public void Add(int userId, SanctionStep step, string reason, string addedBy)
    {
        var now = clock.GetUtcNow();
        store.Add(userId, new(step, reason.Length > ReasonLength ? reason[..ReasonLength] : reason, addedBy, now, now.AddDays(ProbationDays)));
    }

    public IReadOnlyList<PlayerSanction> OnProbation(int userId) => store.OnProbation(userId, clock.GetUtcNow());

    public SanctionStep Next(int userId, SanctionStep topic) =>
        SanctionLadder.Parse(settings.TryGetValue("moderation.sanction.ladder")).Next(OnProbation(userId).Count, topic);

    public void End(int userId, SanctionKind kind) => store.End(userId, kind, clock.GetUtcNow());
}
