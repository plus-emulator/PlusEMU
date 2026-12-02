using Plus.Plugin;

namespace Examples.BattlePass;

/// <param name="GoldPass">The price of the gold pass in the client. An amount of 0 means it is not sold there.</param>
/// <param name="Level">The price of the next tier. An amount of 0 means level up is off.</param>
[Message("battlepass.season")]
public sealed record SeasonMessage(int Id, string Name, DateTime StartsAt, DateTime EndsAt, IReadOnlyList<TierView> Tiers, Price GoldPass, Price Level)
{
    public static readonly SeasonMessage None = new(0, "", DateTime.MinValue, DateTime.MinValue, [], Price.Off, Price.Off);
}

/// <param name="Currency">The currency type: -1 credits, 0 duckets, 5 diamonds, or another activity point type.</param>
public sealed record Price(int Currency, int Amount)
{
    public static readonly Price Off = new(-1, 0);
}

public sealed record TierView(int Level, long XpNeeded, IReadOnlyList<RewardView> Free, IReadOnlyList<RewardView> Gold);

/// <param name="FurniClientId">The id that the client uses for the furni, so the client part can show its picture.</param>
public sealed record RewardView(string Kind, int Amount, int FurniClientId, bool WallFurni, string Badge);

/// <param name="FreeClaimed">The tiers whose free rewards the player claimed.</param>
/// <param name="GoldClaimed">The tiers whose gold rewards the player claimed.</param>
[Message("battlepass.state")]
public sealed record StateMessage(int SeasonId, long Xp, int Level, bool GoldPass, IReadOnlyList<int> FreeClaimed, IReadOnlyList<int> GoldClaimed);

[Message("battlepass.claim")]
public sealed record ClaimRequest(int Level, PassTrack Track = PassTrack.Free);

/// <param name="Error">A short code such as <c>no_gold_pass</c>. The client part turns it into a text.</param>
[Message("battlepass.claim_result")]
public sealed record ClaimResult(bool Ok, string Error = "")
{
    public static readonly ClaimResult Done = new(true);
}

/// <param name="Price">The price that the player confirmed. A purchase at another price is refused.</param>
[Message("battlepass.buy_gold_pass")]
public sealed record BuyGoldPassRequest(Price Price);

/// <param name="Level">The tier to buy. It must be the next tier of the player, so a repeated request buys nothing more.</param>
[Message("battlepass.buy_level")]
public sealed record BuyLevelRequest(int Level, Price Price);

[Message("battlepass.buy_result")]
public sealed record PurchaseResult(bool Ok, string Error = "")
{
    public static readonly PurchaseResult Done = new(true);
}

public sealed class SendFirstData(Progress progress) : IEventHandler<ClientPartReady>
{
    public ValueTask HandleAsync(ClientPartReady e, EventContext context) => progress.SendAllAsync(e.Player);
}

public sealed class ClaimHandler(SeasonCatalog catalog, Progress progress, IStorage storage, IPlayers players) : IRequestHandler<ClaimRequest, ClaimResult>
{
    public ValueTask<ClaimResult> HandleAsync(ClaimRequest request, MessageContext context) => throw new NotImplementedException();
}

public sealed class BuyGoldPassHandler(PassShop shop) : IRequestHandler<BuyGoldPassRequest, PurchaseResult>
{
    public ValueTask<PurchaseResult> HandleAsync(BuyGoldPassRequest request, MessageContext context) => throw new NotImplementedException();
}

public sealed class BuyLevelHandler(PassShop shop) : IRequestHandler<BuyLevelRequest, PurchaseResult>
{
    public ValueTask<PurchaseResult> HandleAsync(BuyLevelRequest request, MessageContext context) => throw new NotImplementedException();
}
