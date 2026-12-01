using Plus.Plugin;

namespace Examples.BattlePass;

[Message("battlepass.season")]
public sealed record SeasonMessage(int Id, string Name, DateTime EndsAt, IReadOnlyList<TierView> Tiers)
{
    public static readonly SeasonMessage None = new(0, "", DateTime.MinValue, []);
}

public sealed record TierView(int Level, long XpNeeded, IReadOnlyList<RewardView> Rewards);

/// <param name="FurniClientId">The id that the client uses for the furni, so the client part can show its picture.</param>
public sealed record RewardView(string Kind, int Amount, int FurniClientId, bool WallFurni, string Badge);

[Message("battlepass.state")]
public sealed record StateMessage(int SeasonId, long Xp, int Level, IReadOnlyList<int> Claimed);

[Message("battlepass.claim")]
public sealed record ClaimRequest(int Level);

[Message("battlepass.claim_result")]
public sealed record ClaimResult(bool Ok, string Error = "")
{
    public static readonly ClaimResult Done = new(true);
}

public sealed class SendFirstData(Progress progress) : IEventHandler<ClientPartReady>
{
    public ValueTask HandleAsync(ClientPartReady e, EventContext context) => progress.SendAllAsync(e.Player);
}

public sealed class ClaimHandler(SeasonCatalog catalog, Progress progress, IStorage storage, IPlayers players) : IMessageHandler<ClaimRequest>
{
    public async ValueTask HandleAsync(ClaimRequest message, MessageContext context)
    {
        var result = await ClaimAsync(context.Player, message.Level);

        if (context.IsRequest) {
            context.Reply(result);
        }

        if (result.Ok) {
            await progress.SendStateAsync(context.Player);
        }
    }

    private async ValueTask<ClaimResult> ClaimAsync(IPlayer player, int level)
    {
        if (catalog.Current is not { } season) {
            return new ClaimResult(false, "no_season");
        }

        if (catalog.TierAt(level) is not { } tier) {
            return new ClaimResult(false, "unknown_tier");
        }

        if (progress.Of(player).Xp < tier.XpNeeded) {
            return new ClaimResult(false, "not_reached");
        }

        var claims = storage.Table<Claim>();

        if (await claims.GetAsync(player.Id, season.Id, level) != null) {
            return new ClaimResult(false, "already_claimed");
        }

        // The keys make a retry after a crash safe: a reward that was given answers AlreadyDone.
        foreach (var reward in catalog.Rewards.Where(reward => reward.Level == level)) {
            await GiveAsync(player.Id, reward, OnceKey.Forever($"battlepass:{season.Id}:{level}:{reward.Slot}:{player.Id}"));
        }

        await claims.UpsertAsync(new Claim { PlayerId = player.Id, SeasonId = season.Id, Level = level, ClaimedAt = DateTime.UtcNow });

        return ClaimResult.Done;
    }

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
