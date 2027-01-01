using Plus.Database;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Rooms.Raids;

public sealed record SavedRaidProtection(RaidProtectionSettings Settings, DateTimeOffset? LastRaidAt);

[Singleton]
public interface IRaidProtectionStore
{
    SavedRaidProtection Load(uint roomId);

    void Save(uint roomId, RaidProtectionSettings settings);

    void SaveRaid(uint roomId, DateTimeOffset startedAt);

    /// <summary>The players who visited the room before and stayed a while. A visit that was part of the last raid does not count.</summary>
    Task<IReadOnlyCollection<int>> FindRegulars(uint roomId, IReadOnlyCollection<int> userIds, DateTimeOffset before, DateTimeOffset? lastRaidAt);
}

public sealed class RaidProtectionStore(IDatabase database) : IRaidProtectionStore
{
    public SavedRaidProtection Load(uint roomId) => throw new NotImplementedException(database.ToString());

    public void Save(uint roomId, RaidProtectionSettings settings) => throw new NotImplementedException();

    public void SaveRaid(uint roomId, DateTimeOffset startedAt) => throw new NotImplementedException();

    public Task<IReadOnlyCollection<int>> FindRegulars(uint roomId, IReadOnlyCollection<int> userIds, DateTimeOffset before, DateTimeOffset? lastRaidAt) =>
        throw new NotImplementedException();
}
