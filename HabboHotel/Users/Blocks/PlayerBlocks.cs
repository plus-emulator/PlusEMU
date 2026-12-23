using System.Collections.Immutable;

namespace Plus.HabboHotel.Users.Blocks;

/// <summary>The blocks of one online user, in both directions, so no check has to ask the database.</summary>
public sealed class PlayerBlocks(IEnumerable<int> blocked, IEnumerable<int> blockedBy)
{
    private ImmutableHashSet<int> _blocked = [.. blocked];
    private ImmutableHashSet<int> _blockedBy = [.. blockedBy];

    public static PlayerBlocks None => new([], []);

    public ImmutableHashSet<int> Blocked => _blocked;
    public ImmutableHashSet<int> BlockedBy => _blockedBy;

    public void SetBlocked(int userId, bool isBlocked) => Set(ref _blocked, userId, isBlocked);

    public void SetBlockedBy(int userId, bool isBlocked) => Set(ref _blockedBy, userId, isBlocked);

    private static void Set(ref ImmutableHashSet<int> users, int userId, bool isBlocked) =>
        ImmutableInterlocked.Update(ref users, current => isBlocked ? current.Add(userId) : current.Remove(userId));
}
