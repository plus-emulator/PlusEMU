using Examples.BattlePass;
using Microsoft.Extensions.DependencyInjection;
using Plus.Plugin;
using Plus.Plugin.Testing;
using Xunit;

namespace Plus.Tests.PluginTesting;

/// <summary>The rules that keep the battle pass example safe: permission keys, once-only keys, prices, the end of a season and the ways to get XP.</summary>
public sealed class BattlePassGuardTests
{
    private static readonly RoomInfo Lobby = new(new(1), "Lobby", new(99), "Owner");
    private static readonly Currency Diamonds = Currency.Diamonds;
    private static readonly Price GoldPassPrice = new(5, 25);
    private static readonly Price LevelPrice = new(5, 5);

    private static async Task<FakeHotel> WithSeasonAsync(DateTime? endsAt = null)
    {
        var hotel = await FakeHotel.StartAsync<BattlePassPlugin>(options => options.Settings["example_season"] = "false");
        await hotel.Storage.Table<Season>().UpsertAsync(new Season { Id = 1, Name = "Winter", StartsAt = DateTime.UtcNow.AddDays(-1), EndsAt = endsAt ?? DateTime.UtcNow.AddDays(30) });
        var tiers = hotel.Storage.Table<Tier>();
        await tiers.UpsertAsync(new Tier { SeasonId = 1, Level = 1, XpNeeded = 4 });
        await tiers.UpsertAsync(new Tier { SeasonId = 1, Level = 2, XpNeeded = 10 });
        var rewards = hotel.Storage.Table<Reward>();
        await rewards.UpsertAsync(new Reward { SeasonId = 1, Level = 1, Slot = 0, Kind = RewardKind.Credits, Amount = 10 });
        await rewards.UpsertAsync(new Reward { SeasonId = 1, Level = 1, Slot = 1, Track = PassTrack.Gold, Kind = RewardKind.Diamonds, Amount = 3 });
        await hotel.Services.GetRequiredService<SeasonCatalog>().LoadAsync();

        return hotel;
    }

    private static async Task<FakePlayer> ReadyPlayerAsync(FakeHotel hotel, string name, int diamonds = 0)
    {
        var player = await hotel.LoginAsync(name);
        player.Wallet[Diamonds] = diamonds;
        await hotel.EnterRoomAsync(player, Lobby);
        await hotel.ClientReadyAsync(player);

        return player;
    }

    private static StateMessage LastState(FakePlayer player) => player.Messages.OfType<StateMessage>().Last();

    [Fact]
    public async Task APlayerWithoutThePermissionKeyCannotUseTheStaffCommands()
    {
        await using var hotel = await WithSeasonAsync();
        var frank = await ReadyPlayerAsync(hotel, "Frank");

        var pass = await hotel.SayAsync(frank, ":givegoldpass Frank");
        var xp = await hotel.SayAsync(frank, ":givepassxp Frank 500");

        Assert.NotEqual(ChatOutcome.Command, pass.Outcome);
        Assert.NotEqual(ChatOutcome.Command, xp.Outcome);
        Assert.Null(await hotel.Storage.Table<GoldPass>().GetAsync(frank.Id, 1));
        Assert.True(LastState(frank).Xp < 10);
    }

    [Fact]
    public async Task AClaimRepeatedAfterACrashPaysNoRewardTwice()
    {
        await using var hotel = await WithSeasonAsync();
        var frank = await ReadyPlayerAsync(hotel, "Frank");
        await hotel.SayAsync(frank, "one");
        await hotel.SayAsync(frank, "two");
        await hotel.RequestFromClientAsync<ClaimResult>(frank, new ClaimRequest(1, PassTrack.Free));

        // A crash after the rewards and before the claim row was stored.
        await hotel.Storage.Table<Claim>().DeleteAsync(frank.Id, 1, 1);
        var repeated = await hotel.RequestFromClientAsync<ClaimResult>(frank, new ClaimRequest(1, PassTrack.Free));

        Assert.Equal(ClaimResult.Done, repeated);
        Assert.Equal(10, frank.Wallet[Currency.Credits]);
        Assert.Equal([1], LastState(frank).FreeClaimed);
    }

    [Fact]
    public async Task ARconCallWithoutOnePlainPlayerIdGivesNothing()
    {
        await using var hotel = await WithSeasonAsync();
        var frank = await hotel.LoginAsync("Frank");
        var id = frank.Id.Value.ToString();

        var answers = new[]
        {
            await hotel.RconAsync("battlepass.give_gold_pass"),
            await hotel.RconAsync("battlepass.give_gold_pass", "Frank"),
            await hotel.RconAsync("battlepass.give_gold_pass", "-" + id),
            await hotel.RconAsync("battlepass.give_gold_pass", "+" + id),
            await hotel.RconAsync("battlepass.give_gold_pass", id + ".0"),
            await hotel.RconAsync("battlepass.give_gold_pass", id, id),
            await hotel.RconAsync("battlepass.give_gold_pass", "0"),
        };

        Assert.All(answers.Take(6), answer => Assert.Equal("Give one player id.", answer.Text));
        Assert.Equal("unknown_player", answers[6].Text);
        Assert.Equal(0, await hotel.Storage.Table<GoldPass>().CountAsync());
    }

    [Fact]
    public async Task APriceWithAnotherCurrencyOrAmountIsRefusedAndTakesNothing()
    {
        await using var hotel = await WithSeasonAsync();
        var frank = await ReadyPlayerAsync(hotel, "Frank", diamonds: 100);
        frank.Wallet[Currency.Credits] = 100;

        var cheaper = await hotel.RequestFromClientAsync<PurchaseResult>(frank, new BuyGoldPassRequest(new Price(5, 1)));
        var otherCurrency = await hotel.RequestFromClientAsync<PurchaseResult>(frank, new BuyGoldPassRequest(new Price(-1, 25)));
        var negative = await hotel.RequestFromClientAsync<PurchaseResult>(frank, new BuyLevelRequest(1, new Price(5, -5)));
        var levelInCredits = await hotel.RequestFromClientAsync<PurchaseResult>(frank, new BuyLevelRequest(1, new Price(-1, 5)));

        Assert.All(new[] { cheaper, otherCurrency, negative, levelInCredits }, answer => Assert.Equal(new PurchaseResult(false, "price_changed"), answer));
        Assert.Equal((100, 100), (frank.Wallet[Diamonds], frank.Wallet[Currency.Credits]));
        Assert.Equal((0L, false), (LastState(frank).Xp, LastState(frank).GoldPass));
    }

    [Fact]
    public async Task APlayerWithAGoldPassFromStaffCannotPayForItAgain()
    {
        await using var hotel = await WithSeasonAsync();
        var frank = await ReadyPlayerAsync(hotel, "Frank", diamonds: 100);
        await hotel.RconAsync("battlepass.give_gold_pass", frank.Id.Value.ToString());

        var bought = await hotel.RequestFromClientAsync<PurchaseResult>(frank, new BuyGoldPassRequest(GoldPassPrice));

        Assert.Equal(new PurchaseResult(false, "already_active"), bought);
        Assert.Equal(100, frank.Wallet[Diamonds]);
    }

    /// <summary>The season has ended by its date, but the season clock has not run yet.</summary>
    [Fact]
    public async Task InTheMinuteBeforeTheSeasonClockNoticesTheEndEveryRequestIsRefused()
    {
        var endsAt = DateTime.UtcNow.AddSeconds(2);
        await using var hotel = await WithSeasonAsync(endsAt);
        var frank = await ReadyPlayerAsync(hotel, "Frank", diamonds: 100);
        await hotel.SayAsync(frank, "one");
        await hotel.SayAsync(frank, "two");
        await Task.Delay(endsAt.AddMilliseconds(100) - DateTime.UtcNow);

        await hotel.SayAsync(frank, "three");
        var claim = await hotel.RequestFromClientAsync<ClaimResult>(frank, new ClaimRequest(1, PassTrack.Free));
        var gold = await hotel.RequestFromClientAsync<PurchaseResult>(frank, new BuyGoldPassRequest(GoldPassPrice));
        var level = await hotel.RequestFromClientAsync<PurchaseResult>(frank, new BuyLevelRequest(2, LevelPrice));
        var website = await hotel.RconAsync("battlepass.give_gold_pass", frank.Id.Value.ToString());

        Assert.Equal(new ClaimResult(false, "season_over"), claim);
        Assert.Equal(new PurchaseResult(false, "season_over"), gold);
        Assert.Equal(new PurchaseResult(false, "season_over"), level);
        Assert.Equal("no_season", website.Text);
        Assert.Equal(100, frank.Wallet[Diamonds]);
        Assert.Equal(4L, LastState(frank).Xp);
    }

    [Fact]
    public async Task APlayerInARoomGetsXpEachMinuteAndAnIdlePlayerGetsNone()
    {
        await using var hotel = await WithSeasonAsync();
        var frank = await ReadyPlayerAsync(hotel, "Frank");
        var anna = await ReadyPlayerAsync(hotel, "Anna");
        var carl = await hotel.LoginAsync("Carl");
        await hotel.ClientReadyAsync(carl);
        anna.IsIdle = true;

        await hotel.AdvanceAsync(TimeSpan.FromMinutes(2));

        Assert.Equal((10L, 0L, 0L), (LastState(frank).Xp, LastState(anna).Xp, LastState(carl).Xp));
    }

    [Fact]
    public async Task AnAchievementAndAGameScoreGiveXp()
    {
        await using var hotel = await WithSeasonAsync();
        var frank = await ReadyPlayerAsync(hotel, "Frank");

        await hotel.PublishAsync(new AchievementUnlocked(frank, "ACH_Test", 1));
        var afterAchievement = LastState(frank).Xp;
        await hotel.PublishAsync(new GameScoreChanged(Lobby.Id, GameTeam.Red, 3, frank));
        await hotel.PublishAsync(new GameScoreChanged(Lobby.Id, GameTeam.Red, 4, null));

        Assert.Equal(50L, afterAchievement);
        Assert.Equal(60L, LastState(frank).Xp);
    }
}
