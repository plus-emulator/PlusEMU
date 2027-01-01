using System.Data;
using Plus.Database;
using Plus.HabboHotel.Items;

namespace Plus.HabboHotel.Catalog.LimitedSales;

public enum RaffleState
{
    Entered,
    Won,
    Lost,
    Cancelled
}

/// <summary>What one player paid to take part, and after the draw the serial that the player won.</summary>
public sealed record RaffleEntry(int OfferId, int UserId, uint FurnitureId, string ExtraData, int Credits, int Points, int PointsType, DateTimeOffset EnteredAt,
    RaffleState State = RaffleState.Entered, uint Serial = 0, uint Series = 0);

public sealed record RafflePrize(Item Item, IReadOnlyCollection<string> BadgeCodes);

public enum RaffleEntryResult
{
    Entered,
    AlreadyEntered,
    SoldOut,
    Closed,
    NotPaid
}

public interface ILimitedRaffleStore
{
    /// <summary>Writes the entry inside the payment of the player.</summary>
    RaffleEntryResult Enter(IDbConnection connection, IDbTransaction transaction, RaffleEntry entry);

    /// <summary>Gives the free serials to the entries in the order that pick returns, once. Answers how many serials are gone, or null when it was drawn before.</summary>
    uint? Draw(int offerId, DateTimeOffset now, Func<int[], int[]> pick);

    /// <summary>Calls off the raffle of an offer that the shop no longer has.</summary>
    void Cancel(int offerId);

    /// <summary>The offers with players that wait for a draw.</summary>
    IReadOnlyCollection<int> Waiting();

    /// <summary>The entries that are decided but not handed over or paid back.</summary>
    IReadOnlyCollection<RaffleEntry> Decided();

    /// <summary>Takes the entry away. False when somebody else did.</summary>
    bool Settle(IDbConnection connection, IDbTransaction transaction, RaffleEntry entry);

    /// <summary>Gives a winner the furni and the badges of the offer that the player does not have. Null when somebody else did.</summary>
    RafflePrize? HandOver(RaffleEntry entry, ItemDefinition definition, IReadOnlyCollection<string> badgeCodes, DateTimeOffset now);

    /// <summary>Gives the money back to a player who is not online.</summary>
    bool PayBack(RaffleEntry entry);
}

public sealed class LimitedRaffleStore(IDatabase database) : ILimitedRaffleStore
{
    public RaffleEntryResult Enter(IDbConnection connection, IDbTransaction transaction, RaffleEntry entry) => throw new NotImplementedException();
    public uint? Draw(int offerId, DateTimeOffset now, Func<int[], int[]> pick) => throw new NotImplementedException();
    public void Cancel(int offerId) => throw new NotImplementedException();
    public IReadOnlyCollection<int> Waiting() => throw new NotImplementedException();
    public IReadOnlyCollection<RaffleEntry> Decided() => throw new NotImplementedException();
    public bool Settle(IDbConnection connection, IDbTransaction transaction, RaffleEntry entry) => throw new NotImplementedException();
    public RafflePrize? HandOver(RaffleEntry entry, ItemDefinition definition, IReadOnlyCollection<string> badgeCodes, DateTimeOffset now) => throw new NotImplementedException();
    public bool PayBack(RaffleEntry entry) => throw new NotImplementedException(database.ToString());
}
