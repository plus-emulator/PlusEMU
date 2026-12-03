using Plus.Plugin;

namespace Examples.BattlePass;

/// <param name="GoldPass">The price of the gold pass in the client. An amount of 0 means it is not sold there.</param>
/// <param name="Level">The price of the next tier. An amount of 0 means level up is off.</param>
[Message("battlepass.season")]
public sealed record SeasonMessage(int Id, string Name, DateTime StartsAt, DateTime EndsAt, IReadOnlyList<TierView> Tiers, Price GoldPass, Price Level)
{
    public static readonly SeasonMessage None = new(0, "", DateTime.MinValue, DateTime.MinValue, [], Price.Off, Price.Off);
}

/// <param name="Currency">The currency type: -1 credits, 0 duckets, 5 diamonds or 103 points of the week.</param>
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
public sealed record ClaimRequest(int Level, PassTrack Track = PassTrack.Free) : IRequest<ClaimResult>;

/// <param name="Error">A short code such as <c>no_gold_pass</c>. The client part turns it into a text.</param>
[Message("battlepass.claim_result")]
public sealed record ClaimResult(bool Ok, string Error = "")
{
    public static readonly ClaimResult Done = new(true);
}

/// <param name="Price">The price that the player confirmed. A purchase at another price is refused.</param>
[Message("battlepass.buy_gold_pass")]
public sealed record BuyGoldPassRequest(Price Price) : IRequest<PurchaseResult>;

/// <param name="Level">The tier to buy. It must be the next tier of the player, so a repeated request buys nothing more.</param>
[Message("battlepass.buy_level")]
public sealed record BuyLevelRequest(int Level, Price Price) : IRequest<PurchaseResult>;

[Message("battlepass.buy_result")]
public sealed record PurchaseResult(bool Ok, string Error = "")
{
    public static readonly PurchaseResult Done = new(true);
}

public sealed class SendFirstData(Progress progress) : IEventHandler<ClientPartReady>
{
    public ValueTask HandleAsync(ClientPartReady e, EventContext context) => progress.SendAllAsync(e.Player);
}

public sealed class ForgetAtLogout(Progress progress) : IEventHandler<PlayerLoggedOut>
{
    public ValueTask HandleAsync(PlayerLoggedOut e, EventContext context)
    {
        progress.Forget(e.Player.Id);

        return ValueTask.CompletedTask;
    }
}

public sealed class ClaimHandler(SeasonCatalog catalog, Progress progress, IStorage storage, IPlayers players, IPluginLog log) : IRequestHandler<ClaimRequest, ClaimResult>
{
    public async ValueTask<ClaimResult> HandleAsync(ClaimRequest request, MessageContext context)
    {
        var result = await ClaimAsync(context.Player, request.Level, request.Track);

        if (result.Ok) {
            await progress.SendStateAsync(context.Player);
        }

        return result;
    }

    private async ValueTask<ClaimResult> ClaimAsync(IPlayer player, int level, PassTrack track)
    {
        if (catalog.Running is not { } season) {
            return new ClaimResult(false, "season_over");
        }

        if (catalog.TierAt(level) is not { } tier) {
            return new ClaimResult(false, "unknown_tier");
        }

        if (track == PassTrack.Gold && !await progress.HasGoldPassAsync(player.Id, season.Id)) {
            return new ClaimResult(false, "no_gold_pass");
        }

        if (await progress.XpAsync(player, season.Id) < tier.XpNeeded) {
            return new ClaimResult(false, "not_reached");
        }

        if (await IsClaimedAsync(player.Id, season.Id, level, track)) {
            return new ClaimResult(false, "already_claimed");
        }

        // The keys make a retry safe: a reward that was given answers AlreadyDone, so a new try pays only what is missing.
        var refused = 0;

        foreach (var reward in catalog.RewardsOf(level, track)) {
            try {
                await GiveAsync(player.Id, reward, OnceKey.Forever($"battlepass:{season.Id}:{level}:{reward.Slot}:{player.Id}"));
            }
            catch (PluginCallException e) {
                refused++;
                log.Warning($"{player.Name} did not get the reward in slot {reward.Slot} of tier {level} of season {season.Id}: {e.Message}");
            }
        }

        if (refused > 0) {
            return new ClaimResult(false, "reward_failed");
        }

        var now = DateTime.UtcNow;

        if (track == PassTrack.Gold) {
            await storage.Table<GoldClaim>().UpsertAsync(new GoldClaim { PlayerId = player.Id, SeasonId = season.Id, Level = level, ClaimedAt = now });
        }
        else {
            await storage.Table<Claim>().UpsertAsync(new Claim { PlayerId = player.Id, SeasonId = season.Id, Level = level, ClaimedAt = now });
        }

        progress.Forget(player.Id);

        return ClaimResult.Done;
    }

    private async ValueTask<bool> IsClaimedAsync(PlayerId playerId, int seasonId, int level, PassTrack track) => track == PassTrack.Gold
        ? await storage.Table<GoldClaim>().GetAsync(playerId, seasonId, level) != null
        : await storage.Table<Claim>().GetAsync(playerId, seasonId, level) != null;

    private ValueTask<GrantResult> GiveAsync(PlayerId playerId, Reward reward, OnceKey once) => reward.Kind switch
    {
        RewardKind.Credits => players.Actions.GiveCurrencyAsync(playerId, Currency.Credits, reward.Amount, once),
        RewardKind.Duckets => players.Actions.GiveCurrencyAsync(playerId, Currency.Duckets, reward.Amount, once),
        RewardKind.Diamonds => players.Actions.GiveCurrencyAsync(playerId, Currency.Diamonds, reward.Amount, once),
        RewardKind.Furni => players.Actions.GiveFurniAsync(playerId, reward.FurniDefinitionId, reward.Amount, once),
        RewardKind.Badge => players.Actions.GiveBadgeAsync(playerId, reward.Badge, once),
        _ => throw new InvalidOperationException($"Unknown reward kind {reward.Kind}."),
    };
}

public sealed class BuyGoldPassHandler(PassShop shop) : IRequestHandler<BuyGoldPassRequest, PurchaseResult>
{
    public ValueTask<PurchaseResult> HandleAsync(BuyGoldPassRequest request, MessageContext context) => shop.BuyGoldPassAsync(context.Player, request.Price);
}

public sealed class BuyLevelHandler(PassShop shop) : IRequestHandler<BuyLevelRequest, PurchaseResult>
{
    public ValueTask<PurchaseResult> HandleAsync(BuyLevelRequest request, MessageContext context) => shop.BuyLevelAsync(context.Player, request.Level, request.Price);
}
