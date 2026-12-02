using System.Globalization;
using Plus.Plugin;

namespace Examples.BattlePass;

public enum GiveResult
{
    Given,
    AlreadyActive,
    NoSeason,
    UnknownPlayer,
}

/// <summary>Gives the gold pass of the running season. Staff and websites use it; a purchase uses it after the payment.</summary>
public sealed class GoldPasses(SeasonCatalog catalog, Progress progress, IStorage storage, IPlayers players, IClientMessages messages, ITexts<BattlePassTexts> texts,
    IPluginLog log)
{
    public async ValueTask<GiveResult> GiveAsync(PlayerId playerId, PassSource source)
    {
        if (catalog.Running is not { } season) {
            return GiveResult.NoSeason;
        }

        var online = players.Find(playerId);

        if (online == null && await players.ProfileAsync(playerId) == null) {
            return GiveResult.UnknownPlayer;
        }

        if (await progress.HasGoldPassAsync(playerId, season.Id)) {
            return GiveResult.AlreadyActive;
        }

        await storage.Table<GoldPass>().UpsertAsync(new GoldPass { PlayerId = playerId, SeasonId = season.Id, Source = source, GivenAt = DateTime.UtcNow });

        if (online == null) {
            return GiveResult.Given;
        }

        if (messages.IsReady(online)) {
            await progress.SendStateAsync(online);
        }
        else {
            await online.BubbleAsync(texts.Value.GoldPassReceived);
        }

        return GiveResult.Given;
    }
}

/// <summary>Sells the gold pass and the next tier. Every payment has a once-only key, so a repeated call never takes twice.</summary>
public sealed class PassShop(SeasonCatalog catalog, Progress progress, GoldPasses passes, IPlayers players, IPluginLog log)
{
    public async ValueTask<PurchaseResult> BuyGoldPassAsync(IPlayer player, Price confirmed)
    {
        if (catalog.Running is not { } season) {
            return Failed("season_over");
        }

        if (await RefusedPriceAsync(player, progress.GoldPassPrice, confirmed) is { } refused) {
            return refused;
        }

        if (await progress.HasGoldPassAsync(player.Id, season.Id)) {
            return Failed("already_active");
        }

        if (!await PayAsync(player, progress.GoldPassPrice, $"battlepass:{season.Id}:gold_pass:{player.Id}")) {
            return Failed("not_enough");
        }

        await passes.GiveAsync(player.Id, PassSource.Bought);

        return PurchaseResult.Done;
    }

    public async ValueTask<PurchaseResult> BuyLevelAsync(IPlayer player, int level, Price confirmed)
    {
        if (catalog.Running is not { } season) {
            return Failed("season_over");
        }

        if (await RefusedPriceAsync(player, progress.LevelPrice, confirmed) is { } refused) {
            return refused;
        }

        var current = catalog.LevelFor(progress.Of(player).Xp);

        if (level <= current) {
            return Failed("already_reached");
        }

        if (level != current + 1) {
            return Failed("unknown_tier");
        }

        if (catalog.TierAt(level) is not { } tier) {
            return Failed("last_tier");
        }

        if (!await PayAsync(player, progress.LevelPrice, $"battlepass:{season.Id}:level:{level}:{player.Id}")) {
            return Failed("not_enough");
        }

        await progress.RaiseXpAsync(player, tier.XpNeeded);

        return PurchaseResult.Done;
    }

    private static PurchaseResult Failed(string error) => new(false, error);

    /// <summary>The player pays only the price that the client showed. After a change of price the client gets the new one.</summary>
    private async ValueTask<PurchaseResult?> RefusedPriceAsync(IPlayer player, Price price, Price confirmed)
    {
        if (price.Amount == 0) {
            return Failed("not_for_sale");
        }

        if (confirmed == price) {
            return null;
        }

        await progress.SendAllAsync(player);

        return Failed("price_changed");
    }

    /// <summary>A key that was used before means that this purchase was paid before, for example just before a crash.</summary>
    private async ValueTask<bool> PayAsync(IPlayer player, Price price, string key)
    {
        try {
            await players.Actions.TakeCurrencyAsync(player.Id, new Currency(price.Currency), price.Amount, key);

            return true;
        }
        catch (PluginCallException e) when (e.Error == CallError.Invalid) {
            log.Debug($"{player.Name} could not pay {price.Amount} of currency {price.Currency}: {e.Message}");

            return false;
        }
    }
}

[Command("givegoldpass", Description = "Gives the gold pass of the battle pass to a player", Permission = "battlepass.staff")]
public sealed class GiveGoldPassCommand(GoldPasses passes, IPlayers players, ITexts<BattlePassTexts> texts) : ICommand<GiveGoldPassCommand.Arguments>
{
    public sealed record Arguments(string Name);

    public async ValueTask ExecuteAsync(CommandContext context, Arguments arguments)
    {
        if (await players.ProfileAsync(arguments.Name) is not { } profile) {
            context.Reply(string.Format(texts.Value.UnknownPlayer, arguments.Name));

            return;
        }

        var reply = await passes.GiveAsync(profile.Id, PassSource.Staff) switch
        {
            GiveResult.Given => texts.Value.GoldPassGiven,
            GiveResult.AlreadyActive => texts.Value.GoldPassAlready,
            GiveResult.NoSeason => texts.Value.NoSeason,
            _ => texts.Value.UnknownPlayer,
        };
        context.Reply(string.Format(reply, profile.Name));
    }
}

/// <summary>Lets a website give the gold pass, for example after a payment. The answer is <c>given</c>, <c>already_active</c>, <c>no_season</c> or <c>unknown_player</c>.</summary>
[RconCommand("battlepass.give_gold_pass")]
public sealed class GiveGoldPassRcon(GoldPasses passes) : IRconCommand
{
    public async ValueTask<string> ExecuteAsync(IReadOnlyList<string> arguments, CancellationToken cancellation)
    {
        if (arguments is not [var text] || !int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var id)) {
            return "Give one player id.";
        }

        return await passes.GiveAsync(new PlayerId(id), PassSource.Website) switch
        {
            GiveResult.Given => "given",
            GiveResult.AlreadyActive => "already_active",
            GiveResult.NoSeason => "no_season",
            _ => "unknown_player",
        };
    }
}
