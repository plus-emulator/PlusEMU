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
public sealed class GoldPasses(SeasonCatalog catalog, Progress progress, IStorage storage, IPlayers players, IClientMessages messages, ITexts<BattlePassTexts> texts)
{
    public ValueTask<GiveResult> GiveAsync(PlayerId playerId, PassSource source) => throw new NotImplementedException();
}

/// <summary>Sells the gold pass and the next tier. Every payment has a once-only key, so a repeated call never takes twice.</summary>
public sealed class PassShop(SeasonCatalog catalog, Progress progress, GoldPasses passes, IPlayers players, ISettings<BattlePassSettings> settings)
{
    public ValueTask<PurchaseResult> BuyGoldPassAsync(IPlayer player, Price confirmed) => throw new NotImplementedException();

    public ValueTask<PurchaseResult> BuyLevelAsync(IPlayer player, int level, Price confirmed) => throw new NotImplementedException();
}

[Command("givegoldpass", Description = "Gives the gold pass of the battle pass to a player", Permission = "battlepass.staff")]
public sealed class GiveGoldPassCommand(GoldPasses passes, IPlayers players, ITexts<BattlePassTexts> texts) : ICommand<GiveGoldPassCommand.Arguments>
{
    public sealed record Arguments(string Name);

    public ValueTask ExecuteAsync(CommandContext context, Arguments arguments) => throw new NotImplementedException();
}

/// <summary>Lets a website give the gold pass, for example after a payment. The answer is <c>given</c>, <c>already_active</c>, <c>no_season</c> or <c>unknown_player</c>.</summary>
[RconCommand("battlepass.give_gold_pass")]
public sealed class GiveGoldPassRcon(GoldPasses passes) : IRconCommand
{
    public ValueTask<string> ExecuteAsync(IReadOnlyList<string> arguments, CancellationToken cancellation) => throw new NotImplementedException();
}
