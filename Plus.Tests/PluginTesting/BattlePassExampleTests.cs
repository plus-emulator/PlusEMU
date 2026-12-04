using Examples.BattlePass;
using Microsoft.Extensions.DependencyInjection;
using Plus.Plugin;
using Plus.Plugin.Testing;
using Xunit;

namespace Plus.Tests.PluginTesting;

/// <summary>The battle pass example in the fake hotel: both tracks, the gold pass, the shop, the end of a season and players with and without the client part.</summary>
public sealed class BattlePassExampleTests
{
    private static readonly RoomInfo Lobby = new(new(1), "Lobby", new(99), "Owner");
    private static readonly Currency Diamonds = Currency.Diamonds;
    private static readonly Price GoldPassPrice = new(5, 25);
    private static readonly Price LevelPrice = new(5, 5);

    /// <summary>
    /// A hotel with the running season Winter. The tiers need 4, 10 and 20 XP; a line of chat gives 2 XP.
    /// Tier 1: free 10 credits, gold 3 diamonds. Tier 2: free 5 duckets, gold 20 credits and the badge GOLD1. Tier 3: free 30 credits, gold 7 diamonds.
    /// </summary>
    private static async Task<FakeHotel> WithSeasonAsync(Action<FakeHotelOptions>? configure = null)
    {
        var hotel = await FakeHotel.StartAsync<BattlePassPlugin>(options =>
        {
            options.Settings["example_season"] = "false";
            configure?.Invoke(options);
        });
        await hotel.Storage.Table<Season>().UpsertAsync(new Season { Id = 1, Name = "Winter", StartsAt = hotel.UtcNow().AddDays(-1), EndsAt = hotel.UtcNow().AddDays(30) });
        var tiers = hotel.Storage.Table<Tier>();
        await tiers.UpsertAsync(new Tier { SeasonId = 1, Level = 1, XpNeeded = 4 });
        await tiers.UpsertAsync(new Tier { SeasonId = 1, Level = 2, XpNeeded = 10 });
        await tiers.UpsertAsync(new Tier { SeasonId = 1, Level = 3, XpNeeded = 20 });
        var rewards = hotel.Storage.Table<Reward>();

        // Free rows are written without a track, as an older version of the plugin left them.
        await rewards.UpsertAsync(new Reward { SeasonId = 1, Level = 1, Slot = 0, Kind = RewardKind.Credits, Amount = 10 });
        await rewards.UpsertAsync(new Reward { SeasonId = 1, Level = 1, Slot = 1, Track = PassTrack.Gold, Kind = RewardKind.Diamonds, Amount = 3 });
        await rewards.UpsertAsync(new Reward { SeasonId = 1, Level = 2, Slot = 0, Kind = RewardKind.Duckets, Amount = 5 });
        await rewards.UpsertAsync(new Reward { SeasonId = 1, Level = 2, Slot = 1, Track = PassTrack.Gold, Kind = RewardKind.Credits, Amount = 20 });
        await rewards.UpsertAsync(new Reward { SeasonId = 1, Level = 2, Slot = 2, Track = PassTrack.Gold, Kind = RewardKind.Badge, Amount = 1, Badge = "GOLD1" });
        await rewards.UpsertAsync(new Reward { SeasonId = 1, Level = 3, Slot = 0, Kind = RewardKind.Credits, Amount = 30 });
        await rewards.UpsertAsync(new Reward { SeasonId = 1, Level = 3, Slot = 1, Track = PassTrack.Gold, Kind = RewardKind.Diamonds, Amount = 7 });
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

    private static async Task ChatAsync(FakeHotel hotel, FakePlayer player, int lines)
    {
        for (var line = 0; line < lines; line++) {
            await hotel.SayAsync(player, $"line {line}");
        }
    }

    private static StateMessage LastState(FakePlayer player) => player.Messages.OfType<StateMessage>().Last();

    private static Task<ClaimResult?> ClaimAsync(FakeHotel hotel, FakePlayer player, int level, PassTrack track) =>
        hotel.RequestFromClientAsync<ClaimResult>(player, new ClaimRequest(level, track));

    private static Task<PurchaseResult?> BuyGoldPassAsync(FakeHotel hotel, FakePlayer player, Price? price = null) =>
        hotel.RequestFromClientAsync<PurchaseResult>(player, new BuyGoldPassRequest(price ?? GoldPassPrice));

    private static Task<PurchaseResult?> BuyLevelAsync(FakeHotel hotel, FakePlayer player, int level) =>
        hotel.RequestFromClientAsync<PurchaseResult>(player, new BuyLevelRequest(level, LevelPrice));

    private static async Task EndSeasonAsync(FakeHotel hotel)
    {
        await hotel.Storage.Table<Season>().UpsertAsync(new Season { Id = 1, Name = "Winter", StartsAt = hotel.UtcNow().AddDays(-31), EndsAt = hotel.UtcNow().AddMinutes(-1) });
        await hotel.AdvanceAsync(TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task TheSeasonMessageHasTheRewardsOfBothTracksAndThePrices()
    {
        await using var hotel = await WithSeasonAsync();
        var frank = await ReadyPlayerAsync(hotel, "Frank");

        var season = Assert.IsType<SeasonMessage>(frank.Messages[0]);
        var state = LastState(frank);

        Assert.Equal(("Winter", 3), (season.Name, season.Tiers.Count));
        Assert.Equal(("Credits", 10), (Assert.Single(season.Tiers[0].Free).Kind, season.Tiers[0].Free[0].Amount));
        Assert.Equal(("Diamonds", 3), (Assert.Single(season.Tiers[0].Gold).Kind, season.Tiers[0].Gold[0].Amount));
        Assert.Equal(["Credits", "Badge"], season.Tiers[1].Gold.Select(reward => reward.Kind));
        Assert.Equal((GoldPassPrice, LevelPrice), (season.GoldPass, season.Level));
        Assert.Equal((1, 0L, 0, false), (state.SeasonId, state.Xp, state.Level, state.GoldPass));
        Assert.Empty(state.FreeClaimed);
        Assert.Empty(state.GoldClaimed);
        Assert.Empty(hotel.Failures);
    }

    [Fact]
    public async Task AFreeClaimGivesOnlyTheFreeRewardsOfAReachedTierOnce()
    {
        await using var hotel = await WithSeasonAsync();
        var frank = await ReadyPlayerAsync(hotel, "Frank");
        await ChatAsync(hotel, frank, 2);

        var first = await ClaimAsync(hotel, frank, 1, PassTrack.Free);
        var again = await ClaimAsync(hotel, frank, 1, PassTrack.Free);
        var early = await ClaimAsync(hotel, frank, 2, PassTrack.Free);

        Assert.Equal(ClaimResult.Done, first);
        Assert.Equal(new ClaimResult(false, "already_claimed"), again);
        Assert.Equal(new ClaimResult(false, "not_reached"), early);
        Assert.Equal(10, frank.Wallet[Currency.Credits]);
        Assert.Equal(0, frank.Wallet[Diamonds]);
        Assert.Equal([1], LastState(frank).FreeClaimed);
        Assert.Empty(LastState(frank).GoldClaimed);
        Assert.Equal(hotel.UtcNow(), (await hotel.Storage.Table<Claim>().GetAsync(frank.Id, 1, 1))!.ClaimedAt);
    }

    [Fact]
    public async Task AGoldClaimWithoutTheGoldPassIsRefusedAndGivesNothing()
    {
        await using var hotel = await WithSeasonAsync();
        var frank = await ReadyPlayerAsync(hotel, "Frank");
        await ChatAsync(hotel, frank, 2);

        var result = await ClaimAsync(hotel, frank, 1, PassTrack.Gold);

        Assert.Equal(new ClaimResult(false, "no_gold_pass"), result);
        Assert.Equal(0, frank.Wallet[Diamonds]);
        Assert.Null(await hotel.Storage.Table<GoldClaim>().GetAsync(frank.Id, 1, 1));
    }

    [Fact]
    public async Task ABoughtGoldPassTakesThePriceOnceAndOpensTheGoldRewardsOfEveryReachedTier()
    {
        await using var hotel = await WithSeasonAsync();
        var frank = await ReadyPlayerAsync(hotel, "Frank", diamonds: 30);
        await ChatAsync(hotel, frank, 5);

        var bought = await BuyGoldPassAsync(hotel, frank);
        var diamondsAfterBuying = frank.Wallet[Diamonds];
        var stateAfterBuying = LastState(frank);
        var tier1 = await ClaimAsync(hotel, frank, 1, PassTrack.Gold);
        var tier2 = await ClaimAsync(hotel, frank, 2, PassTrack.Gold);
        var tier3 = await ClaimAsync(hotel, frank, 3, PassTrack.Gold);
        var boughtAgain = await BuyGoldPassAsync(hotel, frank);
        var pass = await hotel.Storage.Table<GoldPass>().GetAsync(frank.Id, 1);

        Assert.Equal(PurchaseResult.Done, bought);
        Assert.Equal(5, diamondsAfterBuying);
        Assert.True(stateAfterBuying.GoldPass);
        Assert.Equal((ClaimResult.Done, ClaimResult.Done), (tier1, tier2));
        Assert.Equal(new ClaimResult(false, "not_reached"), tier3);
        Assert.Equal(new PurchaseResult(false, "already_active"), boughtAgain);
        Assert.Equal(8, frank.Wallet[Diamonds]);
        Assert.Equal(20, frank.Wallet[Currency.Credits]);
        Assert.Contains("GOLD1", frank.Badges);
        Assert.Equal([1, 2], LastState(frank).GoldClaimed);
        Assert.Empty(LastState(frank).FreeClaimed);
        Assert.Equal((PassSource.Bought, hotel.UtcNow()), (pass!.Source, pass.GivenAt));
        Assert.Equal(hotel.UtcNow(), (await hotel.Storage.Table<GoldClaim>().GetAsync(frank.Id, 1, 1))!.ClaimedAt);
    }

    [Fact]
    public async Task StaffGiveTheGoldPassWithACommandToPlayersOnlineAndOffline()
    {
        await using var hotel = await WithSeasonAsync();
        var staff = (await hotel.LoginAsync("Staff")).Grant("battlepass.staff");
        await hotel.EnterRoomAsync(staff, Lobby);
        var frank = await ReadyPlayerAsync(hotel, "Frank");
        var anna = hotel.AddPlayer("Anna");

        await hotel.SayAsync(staff, ":givegoldpass Frank");
        var given = staff.Whispers[^1];
        await hotel.SayAsync(staff, ":givegoldpass Frank");
        var already = staff.Whispers[^1];
        await hotel.SayAsync(staff, ":givegoldpass Anna");
        var offline = staff.Whispers[^1];
        await hotel.SayAsync(staff, ":givegoldpass Nobody");
        var unknown = staff.Whispers[^1];
        await hotel.LoginAsync(anna);
        await hotel.ClientReadyAsync(anna);

        Assert.Equal("Frank has the gold pass now.", given);
        Assert.Equal("Frank has the gold pass already.", already);
        Assert.Equal("Anna has the gold pass now.", offline);
        Assert.Equal("There is no player with the name Nobody.", unknown);
        Assert.True(LastState(frank).GoldPass);
        Assert.True(LastState(anna).GoldPass);
        Assert.Equal(PassSource.Staff, (await hotel.Storage.Table<GoldPass>().GetAsync(anna.Id, 1))!.Source);
    }

    [Fact]
    public async Task AWebsiteGivesTheGoldPassWithRcon()
    {
        await using var hotel = await WithSeasonAsync();
        var anna = hotel.AddPlayer("Anna");
        var frank = await hotel.LoginAsync("Frank");

        var given = await hotel.RconAsync("battlepass.give_gold_pass", anna.Id.Value.ToString());
        var again = await hotel.RconAsync("battlepass.give_gold_pass", anna.Id.Value.ToString());
        var unknown = await hotel.RconAsync("battlepass.give_gold_pass", "999");
        var online = await hotel.RconAsync("battlepass.give_gold_pass", frank.Id.Value.ToString());
        await hotel.LoginAsync(anna);
        await hotel.ClientReadyAsync(anna);

        Assert.Equal(new RconResult(true, "given"), given);
        Assert.Equal(new RconResult(true, "already_active"), again);
        Assert.Equal(new RconResult(true, "unknown_player"), unknown);
        Assert.Equal(new RconResult(true, "given"), online);
        Assert.True(LastState(anna).GoldPass);
        Assert.Equal(PassSource.Website, (await hotel.Storage.Table<GoldPass>().GetAsync(anna.Id, 1))!.Source);

        // Frank has no client part, so the server part tells him itself.
        Assert.Equal("You have the gold pass of the battle pass now.", Assert.Single(frank.Bubbles).Text);
    }

    [Fact]
    public async Task APurchaseWithoutEnoughCurrencyTakesNothingAndGivesNothing()
    {
        await using var hotel = await WithSeasonAsync();
        var frank = await ReadyPlayerAsync(hotel, "Frank", diamonds: 4);

        var gold = await BuyGoldPassAsync(hotel, frank);
        var level = await BuyLevelAsync(hotel, frank, 1);

        Assert.Equal(new PurchaseResult(false, "not_enough"), gold);
        Assert.Equal(new PurchaseResult(false, "not_enough"), level);
        Assert.Equal(4, frank.Wallet[Diamonds]);
        Assert.Equal((0L, false), (LastState(frank).Xp, LastState(frank).GoldPass));
        Assert.Null(await hotel.Storage.Table<GoldPass>().GetAsync(frank.Id, 1));
    }

    [Fact]
    public async Task AGoldPassPurchaseRepeatedAfterACrashTakesThePriceOnce()
    {
        await using var hotel = await WithSeasonAsync();
        var frank = await ReadyPlayerAsync(hotel, "Frank", diamonds: 30);
        await BuyGoldPassAsync(hotel, frank);

        // A crash after the payment and before the gold pass was stored.
        await hotel.Storage.Table<GoldPass>().DeleteAsync(frank.Id, 1);
        var repeated = await BuyGoldPassAsync(hotel, frank);

        Assert.Equal(PurchaseResult.Done, repeated);
        Assert.Equal(5, frank.Wallet[Diamonds]);
        Assert.True(LastState(frank).GoldPass);
    }

    [Fact]
    public async Task ALevelPurchaseRepeatedAfterACrashTakesThePriceOnce()
    {
        await using var hotel = await WithSeasonAsync();
        var frank = await ReadyPlayerAsync(hotel, "Frank", diamonds: 10);
        await BuyLevelAsync(hotel, frank, 1);

        // A crash after the payment and before the new XP was stored.
        await hotel.Storage.Table<SeasonXp>().DeleteAsync(frank.Id, 1);
        var repeated = await BuyLevelAsync(hotel, frank, 1);

        Assert.Equal(PurchaseResult.Done, repeated);
        Assert.Equal(5, frank.Wallet[Diamonds]);
        Assert.Equal((4L, 1), (LastState(frank).Xp, LastState(frank).Level));
    }

    [Fact]
    public async Task APlayerBuysOnlyTheNextTier()
    {
        await using var hotel = await WithSeasonAsync();
        var frank = await ReadyPlayerAsync(hotel, "Frank", diamonds: 20);
        await ChatAsync(hotel, frank, 1);

        var first = await BuyLevelAsync(hotel, frank, 1);
        var stateAfterFirst = LastState(frank);
        var same = await BuyLevelAsync(hotel, frank, 1);
        var skipping = await BuyLevelAsync(hotel, frank, 3);
        var second = await BuyLevelAsync(hotel, frank, 2);
        var third = await BuyLevelAsync(hotel, frank, 3);
        var beyond = await BuyLevelAsync(hotel, frank, 4);
        var claim = await ClaimAsync(hotel, frank, 3, PassTrack.Free);

        Assert.Equal(PurchaseResult.Done, first);
        Assert.Equal((4L, 1), (stateAfterFirst.Xp, stateAfterFirst.Level));
        Assert.Equal(new PurchaseResult(false, "already_reached"), same);
        Assert.Equal(new PurchaseResult(false, "unknown_tier"), skipping);
        Assert.Equal((PurchaseResult.Done, PurchaseResult.Done), (second, third));
        Assert.Equal(new PurchaseResult(false, "last_tier"), beyond);
        Assert.Equal(ClaimResult.Done, claim);
        Assert.Equal(5, frank.Wallet[Diamonds]);
        Assert.Equal((20L, 3), (LastState(frank).Xp, LastState(frank).Level));
    }

    [Fact]
    public async Task APriceOfZeroStopsTheSaleInTheClient()
    {
        await using var hotel = await WithSeasonAsync(options =>
        {
            options.Settings["gold_pass_price"] = "0";
            options.Settings["level_price"] = "0";
        });
        var frank = await ReadyPlayerAsync(hotel, "Frank", diamonds: 50);

        var season = Assert.IsType<SeasonMessage>(frank.Messages[0]);
        var gold = await BuyGoldPassAsync(hotel, frank, new Price(5, 0));
        var level = await hotel.RequestFromClientAsync<PurchaseResult>(frank, new BuyLevelRequest(1, new Price(5, 0)));
        var website = await hotel.RconAsync("battlepass.give_gold_pass", frank.Id.Value.ToString());

        Assert.Equal((0, 0), (season.GoldPass.Amount, season.Level.Amount));
        Assert.Equal(new PurchaseResult(false, "not_for_sale"), gold);
        Assert.Equal(new PurchaseResult(false, "not_for_sale"), level);
        Assert.Equal(50, frank.Wallet[Diamonds]);
        Assert.Equal("given", website.Text);
    }

    [Fact]
    public async Task APurchaseAtAnOldPriceIsRefusedAndTheClientGetsTheNewPrice()
    {
        await using var hotel = await WithSeasonAsync();
        var frank = await ReadyPlayerAsync(hotel, "Frank", diamonds: 100);
        await hotel.ChangeSettingAsync("gold_pass_price", "40");

        var old = await BuyGoldPassAsync(hotel, frank);
        var diamondsAfterOld = frank.Wallet[Diamonds];
        var newPrice = frank.Messages.OfType<SeasonMessage>().Last().GoldPass;
        var bought = await BuyGoldPassAsync(hotel, frank, new Price(5, 40));

        Assert.Equal(new PurchaseResult(false, "price_changed"), old);
        Assert.Equal(100, diamondsAfterOld);
        Assert.Equal(new Price(5, 40), newPrice);
        Assert.Equal(PurchaseResult.Done, bought);
        Assert.Equal(60, frank.Wallet[Diamonds]);
    }

    [Fact]
    public async Task AfterTheEndOfASeasonEveryRequestIsRefused()
    {
        await using var hotel = await WithSeasonAsync();
        var frank = await ReadyPlayerAsync(hotel, "Frank", diamonds: 50);
        await ChatAsync(hotel, frank, 2);

        await EndSeasonAsync(hotel);
        var claim = await ClaimAsync(hotel, frank, 1, PassTrack.Free);
        var gold = await BuyGoldPassAsync(hotel, frank);
        var level = await BuyLevelAsync(hotel, frank, 2);
        var website = await hotel.RconAsync("battlepass.give_gold_pass", frank.Id.Value.ToString());

        Assert.Equal("The battle pass season Winter has ended.", frank.Bubbles[^1].Text);
        Assert.Equal(0, frank.Messages.OfType<SeasonMessage>().Last().Id);
        Assert.Equal(new ClaimResult(false, "season_over"), claim);
        Assert.Equal(new PurchaseResult(false, "season_over"), gold);
        Assert.Equal(new PurchaseResult(false, "season_over"), level);
        Assert.Equal("no_season", website.Text);
        Assert.Equal(50, frank.Wallet[Diamonds]);
    }

    [Fact]
    public async Task TheGoldPassAndTheProgressEndWithTheSeason()
    {
        await using var hotel = await WithSeasonAsync();
        var frank = await ReadyPlayerAsync(hotel, "Frank", diamonds: 30);
        await ChatAsync(hotel, frank, 2);
        await BuyGoldPassAsync(hotel, frank);
        await ClaimAsync(hotel, frank, 1, PassTrack.Gold);
        await hotel.Storage.Table<Season>().UpsertAsync(new Season { Id = 2, Name = "Spring", StartsAt = hotel.UtcNow().AddMinutes(-1), EndsAt = hotel.UtcNow().AddDays(30) });
        await hotel.Storage.Table<Tier>().UpsertAsync(new Tier { SeasonId = 2, Level = 1, XpNeeded = 4 });

        await EndSeasonAsync(hotel);
        var state = LastState(frank);

        Assert.Equal("Spring", frank.Messages.OfType<SeasonMessage>().Last().Name);
        Assert.Equal((2, 0L, false), (state.SeasonId, state.Xp, state.GoldPass));
        Assert.Empty(state.GoldClaimed);
        Assert.Equal(new ClaimResult(false, "no_gold_pass"), await ClaimAsync(hotel, frank, 1, PassTrack.Gold));
    }

    [Fact]
    public async Task AReadyClientPartGetsTheProgressAfterEachGainAndNoBubbleFromTheServer()
    {
        await using var hotel = await WithSeasonAsync();
        var frank = await hotel.LoginAsync("Frank");
        await hotel.EnterRoomAsync(frank, Lobby);
        await hotel.ClientReadyAsync(frank);

        await hotel.SayAsync(frank, "one");
        var first = Assert.IsType<StateMessage>(frank.Messages[^1]);
        await hotel.SayAsync(frank, "two");
        var second = Assert.IsType<StateMessage>(frank.Messages[^1]);

        // The bar of the client part moves with every gain, and the client part shows the new tier itself.
        Assert.Equal((2L, 0), (first.Xp, first.Level));
        Assert.Equal((4L, 1), (second.Xp, second.Level));
        Assert.Empty(frank.Bubbles);
        Assert.Empty(hotel.Failures);
    }

    [Fact]
    public async Task APlayerWithoutTheClientPartGetsTheNewTierAsABubble()
    {
        await using var hotel = await WithSeasonAsync();
        var frank = await hotel.LoginAsync("Frank");
        await hotel.EnterRoomAsync(frank, Lobby);

        await hotel.SayAsync(frank, "one");
        await hotel.SayAsync(frank, "two");

        Assert.Equal("You reached tier 1 of the battle pass.", Assert.Single(frank.Bubbles).Text);
        Assert.Empty(frank.Messages);
        Assert.Empty(hotel.Failures);
    }

    [Fact]
    public async Task TheTextsOfTheOwnerFillTheirNamedPlaceholders()
    {
        await using var hotel = await WithSeasonAsync(options =>
        {
            options.Texts["tier_reached"] = "Tier {level}!";
            options.Texts["season_ended"] = "{season} is over.";
            options.Texts["xp_given"] = "{xp} XP for {player}.";
            options.Texts["not_online"] = "{player} is away.";
            options.Texts["gold_pass_given"] = "Gold for {player}.";
            options.Texts["gold_pass_already"] = "{player} had gold.";
            options.Texts["unknown_player"] = "Who is {player}?";
        });
        var staff = (await hotel.LoginAsync("Staff")).Grant("battlepass.staff");
        await hotel.EnterRoomAsync(staff, Lobby);
        var frank = await hotel.LoginAsync("Frank");

        await hotel.SayAsync(staff, ":givepassxp Nobody 5");
        await hotel.SayAsync(staff, ":givepassxp Frank 4");
        await hotel.SayAsync(staff, ":givegoldpass Frank");
        await hotel.SayAsync(staff, ":givegoldpass Frank");
        await hotel.SayAsync(staff, ":givegoldpass Nobody");
        await EndSeasonAsync(hotel);

        Assert.Equal(["Nobody is away.", "4 XP for Frank.", "Gold for Frank.", "Frank had gold.", "Who is Nobody?"], staff.Whispers);
        Assert.Equal(["Tier 1!", "You have the gold pass of the battle pass now.", "Winter is over."], frank.Bubbles.Select(bubble => bubble.Text));
        Assert.Empty(hotel.Failures);
    }

    [Fact]
    public async Task AHotelWithoutASeasonGetsTheExampleSeasonWithRewardsOnBothTracks()
    {
        await using var hotel = await FakeHotel.StartAsync<BattlePassPlugin>();
        var frank = await ReadyPlayerAsync(hotel, "Frank");

        var season = Assert.IsType<SeasonMessage>(frank.Messages[0]);

        Assert.True(season.Id > 0);
        Assert.Equal(hotel.UtcNow().AddDays(30), season.EndsAt);
        Assert.True(season.Tiers.Count >= 5);
        Assert.All(season.Tiers, tier => Assert.True(tier.Free.Count > 0 && tier.Gold.Count > 0, $"Tier {tier.Level} needs rewards on both tracks."));
        Assert.Equal(1, await hotel.Storage.Table<Season>().CountAsync());
        Assert.Empty(hotel.Failures);
    }

    [Fact]
    public async Task TheExampleSeasonIsNotFilledWhenTheOwnerSwitchesItOff()
    {
        await using var hotel = await FakeHotel.StartAsync<BattlePassPlugin>(options => options.Settings["example_season"] = "false");

        Assert.Equal(0, await hotel.Storage.Table<Season>().CountAsync());
    }
}
