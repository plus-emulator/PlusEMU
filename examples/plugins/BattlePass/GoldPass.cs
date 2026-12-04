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

/// <summary>Gives the gold pass of a season. Staff and websites use it; a purchase uses it after the payment.</summary>
public sealed class GoldPasses(SeasonCatalog catalog, Progress progress, IStorage storage, IPlayers players, IClientMessages messages, ITexts<BattlePassTexts> texts,
    TimeProvider clock, IPluginLog log)
{
    /// <summary>Gives the gold pass of the running season.</summary>
    public async ValueTask<GiveResult> GiveAsync(PlayerId playerId, PassSource source) =>
        catalog.Running is { } season ? await GiveAsync(playerId, season, source) : GiveResult.NoSeason;

    public async ValueTask<GiveResult> GiveAsync(PlayerId playerId, Season season, PassSource source)
    {
        var online = players.Find(playerId);

        if (online == null && await players.ProfileAsync(playerId) == null) {
            return GiveResult.UnknownPlayer;
        }

        if (await progress.HasGoldPassAsync(playerId, season.Id)) {
            return GiveResult.AlreadyActive;
        }

        await storage.Table<GoldPass>().UpsertAsync(new GoldPass { PlayerId = playerId, SeasonId = season.Id, Source = source, GivenAt = clock.GetUtcNow().UtcDateTime });
        progress.Forget(playerId);

        if (online == null) {
            return GiveResult.Given;
        }

        // The pass is stored. A player who has just left cannot be told, and that does not undo the gift.
        try {
            if (messages.IsReady(online)) {
                await progress.SendStateAsync(online);
            }
            else {
                await Tell.BubbleAsync(online, texts.Value.GoldPassReceived);
            }
        }
        catch (PluginCallException e) {
            log.Debug($"Could not tell {online.Name} about the gold pass: {e.Message}");
        }

        return GiveResult.Given;
    }
}

/// <summary>Sells the gold pass and the next tier. Every payment has a once-only key, so a repeated call never takes twice.</summary>
public sealed class PassShop(SeasonCatalog catalog, Progress progress, GoldPasses passes, IPlayers players, TimeProvider clock, IPluginLog log)
{
    /// <summary>A payment call can take some seconds. Sales close this long before the end, so a payment never crosses the end of its season.</summary>
    private static readonly TimeSpan LastSale = TimeSpan.FromSeconds(60);

    public async ValueTask<PurchaseResult> BuyGoldPassAsync(IPlayer player, Price confirmed)
    {
        if (SeasonOnSale() is not { } season) {
            return Failed("season_over");
        }

        var price = progress.GoldPassPrice;

        if (await RefusedPriceAsync(player, price, confirmed) is { } refused) {
            return refused;
        }

        if (await progress.HasGoldPassAsync(player.Id, season.Id)) {
            return Failed("already_active");
        }

        if (!await PayAsync(player, price, $"battlepass:{season.Id}:gold_pass:{player.Id}")) {
            return Failed("not_enough");
        }

        if (await GivePaidPassAsync(player, season, price) is not (GiveResult.Given or GiveResult.AlreadyActive)) {
            return Failed("reward_failed");
        }

        return PurchaseResult.Done;
    }

    public async ValueTask<PurchaseResult> BuyLevelAsync(IPlayer player, int level, Price confirmed)
    {
        if (SeasonOnSale() is not { } season) {
            return Failed("season_over");
        }

        var price = progress.LevelPrice;

        if (await RefusedPriceAsync(player, price, confirmed) is { } refused) {
            return refused;
        }

        var current = catalog.LevelFor(await progress.XpAsync(player, season.Id));

        if (level <= current) {
            return Failed("already_reached");
        }

        if (catalog.TierAfter(current) is not { } tier) {
            return Failed("last_tier");
        }

        if (level != tier.Level) {
            return Failed("unknown_tier");
        }

        if (!await PayAsync(player, price, $"battlepass:{season.Id}:level:{level}:{player.Id}")) {
            return Failed("not_enough");
        }

        await progress.RaiseXpAsync(player, season.Id, tier.XpNeeded);

        return PurchaseResult.Done;
    }

    private static PurchaseResult Failed(string error) => new(false, error);

    private Season? SeasonOnSale() => catalog.Current is { } season && season.EndsAt - clock.GetUtcNow().UtcDateTime > LastSale ? season : null;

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

    /// <summary>The player has paid, so a pass that is not given is an error. A new try gives it, and the payment key takes nothing twice.</summary>
    private async ValueTask<GiveResult?> GivePaidPassAsync(IPlayer player, Season season, Price price)
    {
        GiveResult? result = null;
        var reason = "";

        try {
            result = await passes.GiveAsync(player.Id, season, PassSource.Bought);
        }
        catch (PluginCallException e) {
            reason = e.Message;
        }

        if (result is not (GiveResult.Given or GiveResult.AlreadyActive)) {
            log.Error($"{player.Name} ({player.Id}) paid {price.Amount} of currency {price.Currency} for the gold pass of season {season.Id}, but did not get it: {result?.ToString() ?? reason}.");
        }

        return result;
    }
}

/// <summary>Checks the currencies of the prices, and sends a new price to the players who are online.</summary>
public sealed class PriceWatch(Progress progress, IPlayers players, IPluginQueue queue, ISettings<BattlePassSettings> settings, IPluginLog log)
{
    private int? _goldPassCurrency;
    private int? _levelCurrency;
    private (Price GoldPass, Price Level) _prices;

    public void Start()
    {
        Check();
        settings.Changed += () => queue.Post(async _ =>
        {
            if (Check()) {
                await Tell.EachAsync(players.Online, log, progress.SendSeasonAsync);
            }
        });
    }

    /// <summary>Warns about a currency that the hotel does not have, once per change. True when a price changed.</summary>
    private bool Check()
    {
        var value = settings.Value;
        CheckCurrency("gold_pass_currency", value.GoldPassCurrency, ref _goldPassCurrency);
        CheckCurrency("level_currency", value.LevelCurrency, ref _levelCurrency);
        var before = _prices;
        _prices = (progress.GoldPassPrice, progress.LevelPrice);

        return _prices != before;
    }

    private void CheckCurrency(string setting, int currency, ref int? checkedBefore)
    {
        if (currency != checkedBefore && !Progress.HotelCurrencies.Contains(currency)) {
            log.Warning($"The setting {setting} is {currency}, but the hotel takes only -1 (credits), 0 (duckets), 5 (diamonds) and 103 (points of the week). This price is not for sale.");
        }

        checkedBefore = currency;
    }
}

[Command("givegoldpass", Description = "Gives the gold pass of the battle pass to a player", Permission = "battlepass.staff")]
public sealed class GiveGoldPassCommand(GoldPasses passes, IPlayers players, ITexts<BattlePassTexts> texts) : ICommand<GiveGoldPassCommand.Arguments>
{
    public sealed record Arguments(string Name);

    public async ValueTask ExecuteAsync(CommandContext context, Arguments arguments)
    {
        if (await players.ProfileAsync(arguments.Name) is not { } profile) {
            context.Reply(texts.Value.UnknownPlayer.Format(new { player = arguments.Name }));

            return;
        }

        var reply = await passes.GiveAsync(profile.Id, PassSource.Staff) switch
        {
            GiveResult.Given => texts.Value.GoldPassGiven,
            GiveResult.AlreadyActive => texts.Value.GoldPassAlready,
            GiveResult.NoSeason => texts.Value.NoSeason,
            _ => texts.Value.UnknownPlayer,
        };
        context.Reply(reply.Format(new { player = profile.Name }));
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
