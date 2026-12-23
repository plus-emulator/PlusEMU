using System.Linq.Expressions;
using Examples.BattlePass;
using Microsoft.Extensions.DependencyInjection;
using Plus.Plugin;
using Plus.Plugin.Testing;
using Xunit;
using BattlePassProgress = Examples.BattlePass.Progress;

namespace Plus.Tests.PluginTesting;

/// <summary>The battle pass example when something goes wrong: a refused reward, a season that changes or ends, a player who leaves, a price that changes.</summary>
public sealed class BattlePassFailureTests
{
    private static readonly RoomInfo Lobby = new(new(1), "Lobby", new(99), "Owner");
    private static readonly Currency Diamonds = Currency.Diamonds;
    private static readonly Price GoldPassPrice = new(5, 25);
    private static readonly Price LevelPrice = new(5, 5);

    /// <summary>A hotel with one running season. The tiers need 4, 10 and 20 XP; a line of chat gives 2 XP. Tier 1 gives 10 credits on the free track.</summary>
    private static async Task<FakeHotel> WithSeasonAsync(int seasonId = 1, TimeSpan? endsIn = null, Action<FakeHotelOptions>? configure = null)
    {
        var hotel = await FakeHotel.StartAsync<BattlePassPlugin>(options =>
        {
            options.Settings["example_season"] = "false";
            configure?.Invoke(options);
        });
        await hotel.Storage.Table<Season>().UpsertAsync(new Season { Id = seasonId, Name = "Winter", StartsAt = hotel.UtcNow().AddDays(-1), EndsAt = hotel.UtcNow().Add(endsIn ?? TimeSpan.FromDays(30)) });
        var tiers = hotel.Storage.Table<Tier>();
        await tiers.UpsertAsync(new Tier { SeasonId = seasonId, Level = 1, XpNeeded = 4 });
        await tiers.UpsertAsync(new Tier { SeasonId = seasonId, Level = 2, XpNeeded = 10 });
        await tiers.UpsertAsync(new Tier { SeasonId = seasonId, Level = 3, XpNeeded = 20 });
        await hotel.Storage.Table<Reward>().UpsertAsync(new Reward { SeasonId = seasonId, Level = 1, Slot = 0, Kind = RewardKind.Credits, Amount = 10 });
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

    private static SeasonMessage LastSeason(FakePlayer player) => player.Messages.OfType<SeasonMessage>().Last();

    private static IEnumerable<string> Warnings(FakeHotel hotel) => hotel.Log.Where(line => line.Level == PluginLogLevel.Warning).Select(line => line.Message);

    private static async Task SetSeasonEndAsync(FakeHotel hotel, DateTime endsAt, int seasonId = 1)
    {
        await hotel.Storage.Table<Season>().UpsertAsync(new Season { Id = seasonId, Name = "Winter", StartsAt = hotel.UtcNow().AddDays(-31), EndsAt = endsAt });
        await hotel.AdvanceAsync(TimeSpan.FromMinutes(1));
    }

    private static PassShop ShopWith(FakeHotel hotel, IPlayers? payments = null, GoldPasses? passes = null)
    {
        var services = hotel.Services;

        return new PassShop(services.GetRequiredService<SeasonCatalog>(), services.GetRequiredService<BattlePassProgress>(), passes ?? services.GetRequiredService<GoldPasses>(),
            payments ?? services.GetRequiredService<IPlayers>(), services.GetRequiredService<TimeProvider>(), services.GetRequiredService<IPluginLog>());
    }

    private static GoldPasses GoldPassesWith(FakeHotel hotel, IPlayers players)
    {
        var services = hotel.Services;

        return new GoldPasses(services.GetRequiredService<SeasonCatalog>(), services.GetRequiredService<BattlePassProgress>(), services.GetRequiredService<IStorage>(), players,
            services.GetRequiredService<IClientMessages>(), services.GetRequiredService<ITexts<BattlePassTexts>>(), services.GetRequiredService<TimeProvider>(), services.GetRequiredService<IPluginLog>());
    }

    /// <summary>The hotel refuses the second of three rewards. Nothing is half done for ever, and a refused request gets an answer.</summary>
    [Fact]
    public async Task ARewardThatTheHotelRefusesLeavesNoHalfPaidClaimAndTheClientGetsAnAnswer()
    {
        await using var hotel = await WithSeasonAsync(configure: options => options.ThrowFailures = false);
        var rewards = hotel.Storage.Table<Reward>();

        // The owner wrote a furni id that the hotel does not have.
        await rewards.UpsertAsync(new Reward { SeasonId = 1, Level = 1, Slot = 1, Kind = RewardKind.Furni, Amount = 1, FurniDefinitionId = 0 });
        await rewards.UpsertAsync(new Reward { SeasonId = 1, Level = 1, Slot = 2, Kind = RewardKind.Credits, Amount = 50 });
        await hotel.AdvanceAsync(TimeSpan.FromMinutes(1));
        var frank = await ReadyPlayerAsync(hotel, "Frank");
        await ChatAsync(hotel, frank, 2);

        var first = await hotel.RequestFromClientAsync<ClaimResult>(frank, new ClaimRequest(1, PassTrack.Free));
        var second = await hotel.RequestFromClientAsync<ClaimResult>(frank, new ClaimRequest(1, PassTrack.Free));
        var credits = frank.Wallet.GetValueOrDefault(Currency.Credits);
        var marked = await hotel.Storage.Table<Claim>().GetAsync(frank.Id, 1, 1) != null;

        Assert.True(first != null && second != null && credits is 0 or 60,
            $"Answers: first={first?.ToString() ?? "none"}, second={second?.ToString() ?? "none"}. Paid {credits} of 60 credits. Claim row stored: {marked}. Failed handlers: {hotel.Failures.Count}.");
    }

    [Fact]
    public async Task ABadRewardRowIsLeftOutOfTheSeasonWithOneWarning()
    {
        await using var hotel = await WithSeasonAsync();
        var lamp = hotel.Rooms.AddDefinition(new FurniDefinition(70, "lamp", "Lamp", FurniKind.Floor, 7000, "default", 1, 1, 1, false, false, false));
        var rewards = hotel.Storage.Table<Reward>();
        await rewards.UpsertAsync(new Reward { SeasonId = 1, Level = 1, Slot = 1, Kind = RewardKind.Furni, Amount = 1, FurniDefinitionId = 999 });
        await rewards.UpsertAsync(new Reward { SeasonId = 1, Level = 1, Slot = 2, Kind = RewardKind.Furni, Amount = 500, FurniDefinitionId = lamp.Id });
        await rewards.UpsertAsync(new Reward { SeasonId = 1, Level = 1, Slot = 3, Kind = RewardKind.Badge, Amount = 1, Badge = "" });
        await rewards.UpsertAsync(new Reward { SeasonId = 1, Level = 1, Slot = 4, Kind = RewardKind.Diamonds, Amount = 0 });
        await rewards.UpsertAsync(new Reward { SeasonId = 1, Level = 1, Slot = 5, Kind = RewardKind.Furni, Amount = 2, FurniDefinitionId = lamp.Id });
        var frank = await ReadyPlayerAsync(hotel, "Frank");
        await hotel.AdvanceAsync(TimeSpan.FromMinutes(3));
        await ChatAsync(hotel, frank, 2);

        var shown = LastSeason(frank).Tiers[0].Free;
        var claim = await hotel.RequestFromClientAsync<ClaimResult>(frank, new ClaimRequest(1, PassTrack.Free));

        Assert.Equal([("Credits", 10), ("Furni", 2)], shown.Select(reward => (reward.Kind, reward.Amount)));
        Assert.Equal(7000, shown[1].FurniClientId);
        Assert.Equal(ClaimResult.Done, claim);
        Assert.Equal((10, 2), (frank.Wallet[Currency.Credits], frank.Furni[lamp.Id]));
        Assert.Equal(4, Warnings(hotel).Count());
        Assert.All([1, 2, 3, 4], slot => Assert.Single(Warnings(hotel), warning => warning.Contains($"slot {slot} ")));
    }

    [Fact]
    public async Task ARewardThatTheHotelRefusesAtTheClaimPaysTheOtherRewardsAndAnswersRewardFailed()
    {
        await using var hotel = await WithSeasonAsync();
        var rewards = hotel.Storage.Table<Reward>();
        await rewards.UpsertAsync(new Reward { SeasonId = 1, Level = 1, Slot = 1, Kind = RewardKind.Badge, Amount = 1, Badge = "NOPE" });
        await rewards.UpsertAsync(new Reward { SeasonId = 1, Level = 1, Slot = 2, Kind = RewardKind.Credits, Amount = 50 });
        await hotel.AdvanceAsync(TimeSpan.FromMinutes(1));
        var frank = await ReadyPlayerAsync(hotel, "Frank");
        await ChatAsync(hotel, frank, 2);
        var services = hotel.Services;
        var players = new ChangedPlayers(services.GetRequiredService<IPlayers>()) { RefusedBadge = "NOPE" };
        var handler = new ClaimHandler(services.GetRequiredService<SeasonCatalog>(), services.GetRequiredService<BattlePassProgress>(), services.GetRequiredService<IStorage>(), players,
            services.GetRequiredService<TimeProvider>(), services.GetRequiredService<IPluginLog>());

        var refused = await handler.HandleAsync(new ClaimRequest(1, PassTrack.Free), new Request(frank));
        var creditsAfterRefusal = frank.Wallet[Currency.Credits];
        var claimedAfterRefusal = await hotel.Storage.Table<Claim>().GetAsync(frank.Id, 1, 1) != null;
        players.RefusedBadge = null;
        var retried = await handler.HandleAsync(new ClaimRequest(1, PassTrack.Free), new Request(frank));

        Assert.Equal(new ClaimResult(false, "reward_failed"), refused);
        Assert.Equal(60, creditsAfterRefusal);
        Assert.False(claimedAfterRefusal);
        Assert.Contains(Warnings(hotel), warning => warning.Contains("Frank") && warning.Contains("slot 1"));
        Assert.Equal(ClaimResult.Done, retried);
        Assert.Equal(60, frank.Wallet[Currency.Credits]);
        Assert.Contains("NOPE", frank.Badges);
        Assert.Equal([1], LastState(frank).FreeClaimed);
    }

    /// <summary>The season ends between the payment and the gift of the gold pass. No price is taken without the pass.</summary>
    [Fact]
    public async Task APurchaseThatCrossesTheEndOfTheSeasonTakesNoPriceWithoutTheGoldPass()
    {
        await using var hotel = await WithSeasonAsync(endsIn: TimeSpan.FromSeconds(2));
        var frank = await ReadyPlayerAsync(hotel, "Frank", diamonds: 30);

        // The payment call returns only after the season has ended. A call may take up to 10 seconds.
        var slow = new ChangedPlayers(hotel.Services.GetRequiredService<IPlayers>()) { DuringPayment = () => hotel.AdvanceAsync(TimeSpan.FromSeconds(3)) };

        var result = await ShopWith(hotel, payments: slow).BuyGoldPassAsync(frank, GoldPassPrice);
        var pass = await hotel.Storage.Table<GoldPass>().GetAsync(frank.Id, 1);

        Assert.True(pass != null || frank.Wallet[Diamonds] == 30, $"The price was taken without the gold pass: answer {result}, diamonds {frank.Wallet[Diamonds]}.");
        Assert.True(pass != null || !result.Ok, $"The answer says Done, but there is no gold pass: {result}.");
    }

    [Fact]
    public async Task PurchasesCloseAMinuteBeforeTheSeasonEndsButClaimsStayOpen()
    {
        await using var hotel = await WithSeasonAsync(endsIn: TimeSpan.FromSeconds(50));
        var frank = await ReadyPlayerAsync(hotel, "Frank", diamonds: 100);
        await ChatAsync(hotel, frank, 2);

        var gold = await hotel.RequestFromClientAsync<PurchaseResult>(frank, new BuyGoldPassRequest(GoldPassPrice));
        var level = await hotel.RequestFromClientAsync<PurchaseResult>(frank, new BuyLevelRequest(2, LevelPrice));
        var claim = await hotel.RequestFromClientAsync<ClaimResult>(frank, new ClaimRequest(1, PassTrack.Free));

        Assert.Equal(new PurchaseResult(false, "season_over"), gold);
        Assert.Equal(new PurchaseResult(false, "season_over"), level);
        Assert.Equal(100, frank.Wallet[Diamonds]);
        Assert.Equal(ClaimResult.Done, claim);
    }

    [Fact]
    public async Task AGoldPassThatIsNotGivenAfterThePaymentIsLoggedAndNotAnsweredWithOk()
    {
        await using var hotel = await WithSeasonAsync();
        var frank = await ReadyPlayerAsync(hotel, "Frank", diamonds: 30);
        var nobody = new ChangedPlayers(hotel.Services.GetRequiredService<IPlayers>()) { KnowsNobody = true };

        var failed = await ShopWith(hotel, passes: GoldPassesWith(hotel, nobody)).BuyGoldPassAsync(frank, GoldPassPrice);
        var retried = await hotel.RequestFromClientAsync<PurchaseResult>(frank, new BuyGoldPassRequest(GoldPassPrice));

        Assert.Equal(new PurchaseResult(false, "reward_failed"), failed);
        Assert.Contains(hotel.Log, line => line.Level == PluginLogLevel.Error && line.Message.Contains("Frank") && line.Message.Contains("25"));
        Assert.Equal(PurchaseResult.Done, retried);
        Assert.Equal(5, frank.Wallet[Diamonds]);
        Assert.True(LastState(frank).GoldPass);
    }

    /// <summary>The owner changes the price while a purchase runs. The player pays only the price that the player confirmed.</summary>
    [Fact]
    public async Task ThePriceThatIsTakenIsThePriceThatThePlayerConfirmed()
    {
        await using var hotel = await WithSeasonAsync();
        var frank = await ReadyPlayerAsync(hotel, "Frank", diamonds: 100);
        var services = hotel.Services;

        // A changed setting is visible at once, also in the middle of a handler. Here it changes while the plugin reads the gold pass row.
        var storage = new StorageWithAStep(services.GetRequiredService<IStorage>(), typeof(GoldPass), () => hotel.ChangeSettingAsync("gold_pass_price", "40"));
        var progress = new BattlePassProgress(services.GetRequiredService<SeasonCatalog>(), storage, services.GetRequiredService<IClientMessages>(), services.GetRequiredService<ITexts<BattlePassTexts>>(),
            services.GetRequiredService<ISettings<BattlePassSettings>>());
        var shop = new PassShop(services.GetRequiredService<SeasonCatalog>(), progress, services.GetRequiredService<GoldPasses>(), services.GetRequiredService<IPlayers>(),
            services.GetRequiredService<TimeProvider>(), services.GetRequiredService<IPluginLog>());

        var result = await shop.BuyGoldPassAsync(frank, GoldPassPrice);
        var taken = 100 - frank.Wallet[Diamonds];

        Assert.True(taken is 0 or 25, $"The player confirmed 25 diamonds and paid {taken}. Answer: {result}.");
    }

    /// <summary>The owner makes a season longer after it has ended. The XP of that season is still there.</summary>
    [Fact]
    public async Task ASeasonThatRunsAgainAfterAShortStopKeepsTheXpOfThePlayersWhoAreOnline()
    {
        await using var hotel = await WithSeasonAsync();
        var frank = await ReadyPlayerAsync(hotel, "Frank");
        var anna = await ReadyPlayerAsync(hotel, "Anna");
        await ChatAsync(hotel, frank, 3);
        await ChatAsync(hotel, anna, 3);
        await hotel.LogoutAsync(anna);

        await SetSeasonEndAsync(hotel, hotel.UtcNow().AddMinutes(-1));
        await SetSeasonEndAsync(hotel, hotel.UtcNow().AddDays(7));
        await hotel.LoginAsync(anna);
        await hotel.ClientReadyAsync(anna);

        Assert.Equal(6L, LastState(anna).Xp);
        Assert.True(LastState(frank).Xp >= 6, $"Frank had 6 XP in this season and has {LastState(frank).Xp} now.");
    }

    /// <summary>A short season inside a long one does not wipe the XP of the long one.</summary>
    [Fact]
    public async Task AShortSeasonInsideALongSeasonDoesNotWipeTheXpOfTheLongSeason()
    {
        await using var hotel = await WithSeasonAsync();
        var frank = await ReadyPlayerAsync(hotel, "Frank");
        await ChatAsync(hotel, frank, 3);
        var seasons = hotel.Storage.Table<Season>();

        await seasons.UpsertAsync(new Season { Id = 2, Name = "Weekend", StartsAt = hotel.UtcNow().AddMinutes(-1), EndsAt = hotel.UtcNow().AddDays(2) });
        await hotel.AdvanceAsync(TimeSpan.FromMinutes(1));
        await seasons.UpsertAsync(new Season { Id = 2, Name = "Weekend", StartsAt = hotel.UtcNow().AddDays(-3), EndsAt = hotel.UtcNow().AddMinutes(-1) });
        await hotel.AdvanceAsync(TimeSpan.FromMinutes(1));

        Assert.Equal(1, LastState(frank).SeasonId);
        Assert.True(LastState(frank).Xp >= 6, $"Frank had 6 XP in the season Winter and has {LastState(frank).Xp} now.");
    }

    [Fact]
    public async Task ABoughtLevelIsStoredAtOnce()
    {
        await using var hotel = await WithSeasonAsync();
        var frank = await ReadyPlayerAsync(hotel, "Frank", diamonds: 10);

        var bought = await hotel.RequestFromClientAsync<PurchaseResult>(frank, new BuyLevelRequest(1, LevelPrice));
        var stored = await hotel.Storage.Table<SeasonXp>().GetAsync(frank.Id, 1);

        Assert.Equal(PurchaseResult.Done, bought);
        Assert.Equal(4L, stored?.Xp);
    }

    /// <summary>The owner changes a reward of the running season. The client shows what the server pays.</summary>
    [Fact]
    public async Task AChangeOfTheRunningSeasonReachesThePlayersWhoAreOnline()
    {
        await using var hotel = await WithSeasonAsync();
        var frank = await ReadyPlayerAsync(hotel, "Frank");
        await ChatAsync(hotel, frank, 2);

        await hotel.Storage.Table<Reward>().UpsertAsync(new Reward { SeasonId = 1, Level = 1, Slot = 0, Kind = RewardKind.Credits, Amount = 99 });
        await hotel.AdvanceAsync(TimeSpan.FromMinutes(1));
        var shown = LastSeason(frank).Tiers[0].Free[0].Amount;
        await hotel.RequestFromClientAsync<ClaimResult>(frank, new ClaimRequest(1, PassTrack.Free));
        var paid = frank.Wallet[Currency.Credits];

        Assert.Equal(paid, shown);
    }

    [Fact]
    public async Task ANewPriceReachesThePlayersWhoAreOnlineAtOnce()
    {
        await using var hotel = await WithSeasonAsync();
        var frank = await ReadyPlayerAsync(hotel, "Frank");

        await hotel.ChangeSettingAsync("level_price", "8");

        Assert.Equal((GoldPassPrice, new Price(5, 8)), (LastSeason(frank).GoldPass, LastSeason(frank).Level));
    }

    [Fact]
    public async Task AnUnchangedSeasonIsNotSentAgain()
    {
        await using var hotel = await WithSeasonAsync();
        var frank = await ReadyPlayerAsync(hotel, "Frank");
        var sent = frank.Messages.OfType<SeasonMessage>().Count();

        await hotel.AdvanceAsync(TimeSpan.FromMinutes(3));
        await hotel.ChangeSettingAsync("xp_per_chat", "3");

        Assert.Equal(sent, frank.Messages.OfType<SeasonMessage>().Count());
    }

    [Fact]
    public async Task ASeasonReadThatFailsKeepsTheSeasonAsItWas()
    {
        await using var hotel = await WithSeasonAsync();
        var services = hotel.Services;
        var storage = new StorageWithAStep(services.GetRequiredService<IStorage>(), typeof(Reward), () => throw new PluginCallException(CallError.Unavailable, "The hotel is busy."),
            readsOfMany: true);
        var catalog = new SeasonCatalog(storage, services.GetRequiredService<IFurniDirectory>(), services.GetRequiredService<TimeProvider>(), services.GetRequiredService<IPluginLog>());
        await hotel.Storage.Table<Season>().UpsertAsync(new Season { Id = 2, Name = "Spring", StartsAt = hotel.UtcNow().AddMinutes(-1), EndsAt = hotel.UtcNow().AddDays(1) });
        await hotel.Storage.Table<Tier>().UpsertAsync(new Tier { SeasonId = 2, Level = 1, XpNeeded = 100 });

        var failed = await Record.ExceptionAsync(async () => await catalog.LoadAsync());
        var (current, tiers) = (catalog.Current?.Id, catalog.Tiers.Count);
        await catalog.LoadAsync();

        Assert.IsType<PluginCallException>(failed);
        Assert.Equal((null, 0), (current, tiers));
        Assert.Equal((2, 1), (catalog.Current?.Id, catalog.Tiers.Count));
    }

    [Fact]
    public async Task ASeasonWithAnIdBelowOneDoesNotRun()
    {
        await using var hotel = await WithSeasonAsync(seasonId: 0);
        var frank = await ReadyPlayerAsync(hotel, "Frank", diamonds: 100);
        await hotel.AdvanceAsync(TimeSpan.FromMinutes(2));

        var gold = await hotel.RequestFromClientAsync<PurchaseResult>(frank, new BuyGoldPassRequest(GoldPassPrice));

        Assert.Equal(0, LastSeason(frank).Id);
        Assert.Equal(new PurchaseResult(false, "season_over"), gold);
        Assert.Equal(100, frank.Wallet[Diamonds]);
        Assert.Single(Warnings(hotel), warning => warning.Contains("id 0"));
    }

    [Fact]
    public async Task ASeasonWithMoreTiersThanTheLimitGetsOneWarning()
    {
        await using var hotel = await WithSeasonAsync();

        for (var level = 4; level <= 250; level++) {
            await hotel.Storage.Table<Tier>().UpsertAsync(new Tier { SeasonId = 1, Level = level, XpNeeded = level * 10 });
        }

        await hotel.AdvanceAsync(TimeSpan.FromMinutes(3));

        Assert.Equal(200, hotel.Services.GetRequiredService<SeasonCatalog>().Tiers.Count);
        Assert.Single(Warnings(hotel), warning => warning.Contains("200 tiers"));
    }

    [Fact]
    public async Task APlayerBuysTheNextTierAlsoWhenTheTierNumbersHaveAGap()
    {
        await using var hotel = await WithSeasonAsync();
        await hotel.Storage.Table<Tier>().DeleteAsync(1, 3);
        await hotel.Storage.Table<Tier>().UpsertAsync(new Tier { SeasonId = 1, Level = 5, XpNeeded = 20 });
        await hotel.AdvanceAsync(TimeSpan.FromMinutes(1));
        var frank = await ReadyPlayerAsync(hotel, "Frank", diamonds: 20);
        await ChatAsync(hotel, frank, 5);

        var skipping = await hotel.RequestFromClientAsync<PurchaseResult>(frank, new BuyLevelRequest(3, LevelPrice));
        var next = await hotel.RequestFromClientAsync<PurchaseResult>(frank, new BuyLevelRequest(5, LevelPrice));
        var beyond = await hotel.RequestFromClientAsync<PurchaseResult>(frank, new BuyLevelRequest(6, LevelPrice));

        Assert.Equal(new PurchaseResult(false, "unknown_tier"), skipping);
        Assert.Equal(PurchaseResult.Done, next);
        Assert.Equal(new PurchaseResult(false, "last_tier"), beyond);
        Assert.Equal((20L, 5), (LastState(frank).Xp, LastState(frank).Level));
        Assert.Equal(15, frank.Wallet[Diamonds]);
    }

    /// <summary>The hotel has only the currencies -1, 0, 5 and 103. A price in another type is not for sale and never answers that the player has too little.</summary>
    [Fact]
    public async Task APriceInACurrencyThatTheHotelDoesNotHaveIsNotForSale()
    {
        await using var hotel = await WithSeasonAsync(configure: options => options.Settings["gold_pass_currency"] = "101");
        var frank = await ReadyPlayerAsync(hotel, "Frank");
        frank.Wallet[new Currency(101)] = 100;

        var result = await hotel.RequestFromClientAsync<PurchaseResult>(frank, new BuyGoldPassRequest(new Price(101, 25)));

        Assert.NotEqual(new PurchaseResult(false, "not_enough"), result);
        Assert.Equal(new PurchaseResult(false, "not_for_sale"), result);
        Assert.Equal(0, LastSeason(frank).GoldPass.Amount);
        Assert.Equal(100, frank.Wallet[new Currency(101)]);
    }

    [Fact]
    public async Task ACurrencyThatTheHotelDoesNotHaveGivesOneWarningAtTheStartAndAtAChange()
    {
        await using var hotel = await WithSeasonAsync(configure: options => options.Settings["gold_pass_currency"] = "101");
        var frank = await ReadyPlayerAsync(hotel, "Frank", diamonds: 50);

        var atStart = Warnings(hotel).Count(warning => warning.Contains("gold_pass_currency"));
        await hotel.ChangeSettingAsync("xp_per_chat", "3");
        var afterOtherChange = Warnings(hotel).Count(warning => warning.Contains("gold_pass_currency"));
        await hotel.ChangeSettingAsync("level_currency", "102");
        var level = await hotel.RequestFromClientAsync<PurchaseResult>(frank, new BuyLevelRequest(1, new Price(102, 5)));
        await hotel.ChangeSettingAsync("level_currency", "103");

        Assert.Equal((1, 1), (atStart, afterOtherChange));
        Assert.Single(Warnings(hotel), warning => warning.Contains("level_currency"));
        Assert.Equal(new PurchaseResult(false, "not_for_sale"), level);
        Assert.Equal(new Price(103, 5), LastSeason(frank).Level);
        Assert.Equal(50, frank.Wallet[Diamonds]);
    }

    /// <summary>A player logs out while the season clock tells the players about a new season. The other players are still told.</summary>
    [Fact]
    public async Task TheSeasonClockTellsTheOtherPlayersWhenOnePlayerHasLeft()
    {
        await using var hotel = await WithSeasonAsync();
        var gone = await ReadyPlayerAsync(hotel, "Gone");
        var frank = await ReadyPlayerAsync(hotel, "Frank");
        var services = hotel.Services;

        // The list of a plugin does not change while a job runs. So a player who logs out during the job is still in the list of the job.
        var players = new ChangedPlayers(services.GetRequiredService<IPlayers>()) { StaleList = [gone, frank] };
        var clock = new SeasonClock(services.GetRequiredService<SeasonCatalog>(), services.GetRequiredService<BattlePassProgress>(), players, services.GetRequiredService<IPluginLog>(),
            services.GetRequiredService<ITexts<BattlePassTexts>>());
        await hotel.Storage.Table<Season>().UpsertAsync(new Season { Id = 1, Name = "Winter", StartsAt = hotel.UtcNow().AddDays(-31), EndsAt = hotel.UtcNow().AddMinutes(-1) });
        await hotel.LogoutAsync(gone);

        var firstRun = await Record.ExceptionAsync(async () => await clock.RunAsync(CancellationToken.None));
        var secondRun = await Record.ExceptionAsync(async () => await clock.RunAsync(CancellationToken.None));
        var shownToFrank = LastSeason(frank);

        Assert.True(shownToFrank.Id == 0, $"Frank's client still shows season {shownToFrank.Id}. First run: {firstRun?.Message ?? "ok"}. Second run: {secondRun?.Message ?? "ok"}.");
    }

    [Fact]
    public async Task TheRoomJobGivesXpToTheOtherPlayersWhenOnePlayerHasLeft()
    {
        await using var hotel = await WithSeasonAsync();
        var gone = await hotel.LoginAsync("Gone");
        await hotel.EnterRoomAsync(gone, Lobby);
        var frank = await ReadyPlayerAsync(hotel, "Frank");
        var services = hotel.Services;
        var players = new ChangedPlayers(services.GetRequiredService<IPlayers>()) { StaleList = [new LeftPlayer(gone.Id, Lobby.Id), frank] };
        var job = new XpForTimeInRoom(services.GetRequiredService<BattlePassProgress>(), players, services.GetRequiredService<ISettings<BattlePassSettings>>(),
            services.GetRequiredService<IPluginLog>());
        await hotel.LogoutAsync(gone);

        var run = await Record.ExceptionAsync(async () => await job.RunAsync(CancellationToken.None));

        Assert.Null(run);
        Assert.Equal(5L, LastState(frank).Xp);
    }

    [Fact]
    public async Task GivingTheGoldPassToAPlayerWhoJustLeftAnswersGiven()
    {
        await using var hotel = await WithSeasonAsync();
        var gone = await hotel.LoginAsync("Gone");
        var players = new ChangedPlayers(hotel.Services.GetRequiredService<IPlayers>()) { StalePlayer = new LeftPlayer(gone.Id, null) };
        await hotel.LogoutAsync(gone);

        var given = await GoldPassesWith(hotel, players).GiveAsync(gone.Id, PassSource.Website);

        Assert.Equal(GiveResult.Given, given);
        Assert.NotNull(await hotel.Storage.Table<GoldPass>().GetAsync(gone.Id, 1));
    }

    [Fact]
    public async Task AnEmptyTextSwitchesItsBubbleOff()
    {
        await using var hotel = await WithSeasonAsync(configure: options =>
        {
            options.ThrowFailures = false;
            options.Texts["tier_reached"] = "";
            options.Texts["season_ended"] = "";
        });
        var frank = await hotel.LoginAsync("Frank");
        await hotel.EnterRoomAsync(frank, Lobby);

        await ChatAsync(hotel, frank, 2);
        frank.IsIdle = true;
        await SetSeasonEndAsync(hotel, hotel.UtcNow().AddMinutes(-1));

        Assert.Empty(frank.Bubbles);
        Assert.Empty(hotel.Failures);
        Assert.Equal(4L, (await hotel.Storage.Table<SeasonXp>().GetAsync(frank.Id, 1))?.Xp);
    }

    /// <summary>The state reads the claims of the running season only, so old seasons never push them out.</summary>
    [Fact]
    public async Task TheStateHasTheClaimsOfTheRunningSeasonAlsoAfterManyOldSeasons()
    {
        await using var hotel = await WithSeasonAsync(seasonId: 50);
        var frank = await ReadyPlayerAsync(hotel, "Frank");
        var claims = hotel.Storage.Table<Claim>();

        for (var season = 1; season <= 10; season++) {
            for (var level = 1; level <= 100; level++) {
                await claims.UpsertAsync(new Claim { PlayerId = frank.Id, SeasonId = season, Level = level, ClaimedAt = hotel.UtcNow().AddDays(-400) });
            }
        }

        await ChatAsync(hotel, frank, 2);
        var claim = await hotel.RequestFromClientAsync<ClaimResult>(frank, new ClaimRequest(1, PassTrack.Free));

        Assert.Equal(ClaimResult.Done, claim);
        Assert.Equal([1], LastState(frank).FreeClaimed);
    }

    /// <summary>The owner deletes the old example season to get a new one. The gold passes, claims and XP of the old one do not count for the new one.</summary>
    [Fact]
    public async Task ANewExampleSeasonDoesNotTakeOverTheGoldPassesAndClaimsOfTheOldOne()
    {
        await using var hotel = await FakeHotel.StartAsync<BattlePassPlugin>();
        var frank = await ReadyPlayerAsync(hotel, "Frank", diamonds: 30);
        await ChatAsync(hotel, frank, 10);
        await hotel.RequestFromClientAsync<PurchaseResult>(frank, new BuyGoldPassRequest(GoldPassPrice));
        await hotel.RequestFromClientAsync<ClaimResult>(frank, new ClaimRequest(1, PassTrack.Free));
        var seasonBefore = LastState(frank).SeasonId;

        foreach (var tier in await hotel.Storage.Table<Tier>().WhereAsync(tier => tier.SeasonId, seasonBefore, 200)) {
            await hotel.Storage.Table<Tier>().DeleteAsync(tier.SeasonId, tier.Level);
        }

        foreach (var reward in await hotel.Storage.Table<Reward>().WhereAsync(reward => reward.SeasonId, seasonBefore, 800)) {
            await hotel.Storage.Table<Reward>().DeleteAsync(reward.SeasonId, reward.Level, reward.Slot);
        }

        await hotel.Storage.Table<Season>().DeleteAsync(seasonBefore);

        // What the plugin does at its next start.
        await hotel.Services.GetRequiredService<ExampleSeason>().FillWhenEmptyAsync();
        await hotel.Services.GetRequiredService<SeasonCatalog>().LoadAsync();
        await hotel.Services.GetRequiredService<BattlePassProgress>().SendAllAsync(frank);
        var state = LastState(frank);

        Assert.True(!state.GoldPass && state.FreeClaimed.Count == 0 && state.Xp == 0,
            $"The new example season {state.SeasonId} took over: gold pass {state.GoldPass}, claimed {string.Join(",", state.FreeClaimed)}, XP {state.Xp}.");
    }

    [Fact]
    public async Task TheXpCommandDoesNotSayThatXpWasGivenWhenNothingWasGiven()
    {
        await using var hotel = await WithSeasonAsync();
        var staff = (await hotel.LoginAsync("Staff")).Grant("battlepass.staff");
        await hotel.EnterRoomAsync(staff, Lobby);
        var frank = await ReadyPlayerAsync(hotel, "Frank");

        await hotel.SayAsync(staff, ":givepassxp Frank -5");
        var negative = staff.Whispers[^1];
        await hotel.SayAsync(staff, ":givepassxp Frank 0");
        var zero = staff.Whispers[^1];
        await SetSeasonEndAsync(hotel, hotel.UtcNow().AddMinutes(-1));
        await hotel.SayAsync(staff, ":givepassxp Frank 50");
        var noSeason = staff.Whispers[^1];

        Assert.Equal(0L, LastState(frank).Xp);
        Assert.Equal("Use :givepassxp <name> <amount> with an amount of 1 or more.", negative);
        Assert.Equal(negative, zero);
        Assert.Equal("No season of the battle pass runs now.", noSeason);
    }

    private sealed class Request(IPlayer player) : MessageContext
    {
        public override IPlayer Player => player;
        public override CancellationToken Cancellation => CancellationToken.None;
    }

    /// <summary>A player who logged out while a job ran. The job still sees the player as online, and each call for the player fails.</summary>
    private sealed class LeftPlayer(PlayerId id, RoomId? roomId) : IPlayer
    {
        private readonly Dictionary<Type, object> _data = [];

        public PlayerId Id => id;
        public string Name => "Gone";
        public string Look => "";
        public string Gender => "M";
        public string Motto => "";
        public RoomId? RoomId => roomId;
        public AvatarId? Avatar => null;
        public bool IsIdle => false;
        public bool IsOnline => true;
        public TData Data<TData>() where TData : class, new() => (TData)(_data.TryGetValue(typeof(TData), out var data) ? data : _data[typeof(TData)] = new TData());
        public bool Has(string permissionKey) => false;
        public int Number(string permissionKey, int fallback) => fallback;
        public ValueTask<IReadOnlyList<CommandInfo>> CommandsAsync() => throw Gone();
        public ValueTask<bool> IsFriendAsync(PlayerId other) => throw Gone();
        public ValueTask ShowFriendCategoriesAsync(FriendCategories categories) => throw Gone();
        public ValueTask WhisperAsync(string text) => throw Gone();
        public ValueTask AlertAsync(string text) => throw Gone();
        public ValueTask BubbleAsync(string text, string image = "") => throw Gone();

        private PluginCallException Gone() => new(CallError.NotFound, $"The player {id} is not online.");
    }

    /// <summary>The players of the fake hotel, with the changes that a test sets.</summary>
    private sealed class ChangedPlayers(IPlayers inner) : IPlayers, IPlayerActions
    {
        /// <summary>The list of online players as a job saw it when it started.</summary>
        public IReadOnlyCollection<IPlayer>? StaleList { get; init; }

        /// <summary>A player who logged out, but whom the plugin still finds.</summary>
        public IPlayer? StalePlayer { get; init; }

        public bool KnowsNobody { get; init; }
        public string? RefusedBadge { get; set; }

        /// <summary>Runs before a payment returns, for example to let fake time pass.</summary>
        public Func<Task>? DuringPayment { get; init; }

        public IReadOnlyCollection<IPlayer> Online => StaleList ?? inner.Online;
        public IPlayerActions Actions => this;

        public IPlayer? Find(PlayerId playerId) => KnowsNobody ? null : StalePlayer?.Id == playerId ? StalePlayer : inner.Find(playerId);
        public IPlayer? Find(string name) => KnowsNobody ? null : inner.Find(name);
        public async ValueTask<PlayerProfile?> ProfileAsync(PlayerId playerId) => KnowsNobody ? null : await inner.ProfileAsync(playerId);
        public async ValueTask<PlayerProfile?> ProfileAsync(string name) => KnowsNobody ? null : await inner.ProfileAsync(name);
        public ValueTask<IReadOnlyDictionary<PlayerId, PlayerProfile>> ProfilesAsync(IReadOnlyCollection<PlayerId> players) => inner.ProfilesAsync(players);
        public ValueTask<int> CountFurniAsync(PlayerId player, int definitionId) => inner.CountFurniAsync(player, definitionId);

        public async ValueTask<GrantResult> TakeCurrencyAsync(PlayerId playerId, Currency currency, int amount, OnceKey once)
        {
            var result = await inner.Actions.TakeCurrencyAsync(playerId, currency, amount, once);

            if (DuringPayment != null) {
                await DuringPayment();
            }

            return result;
        }

        public ValueTask<GrantResult> GiveBadgeAsync(PlayerId playerId, string badge, OnceKey once) => badge == RefusedBadge
            ? throw new PluginCallException(CallError.Invalid, "The hotel does not give this badge.")
            : inner.Actions.GiveBadgeAsync(playerId, badge, once);

        public ValueTask<GrantResult> GiveCurrencyAsync(PlayerId playerId, Currency currency, int amount, OnceKey once) => inner.Actions.GiveCurrencyAsync(playerId, currency, amount, once);
        public ValueTask<GrantResult> GiveFurniAsync(PlayerId playerId, int furniDefinitionId, int amount, OnceKey once) => inner.Actions.GiveFurniAsync(playerId, furniDefinitionId, amount, once);
        public ValueTask<bool> DeleteFurniAsync(PlayerId playerId, IReadOnlyCollection<FurniId> furni) => inner.Actions.DeleteFurniAsync(playerId, furni);
        public ValueTask<GrantResult> TakeBadgeAsync(PlayerId playerId, string badge, OnceKey once) => inner.Actions.TakeBadgeAsync(playerId, badge, once);
        public ValueTask<bool> SetLookAsync(PlayerId playerId, string look, string gender) => inner.Actions.SetLookAsync(playerId, look, gender);
        public ValueTask SetMottoAsync(PlayerId playerId, string motto) => inner.Actions.SetMottoAsync(playerId, motto);
        public ValueTask GiveEffectAsync(PlayerId playerId, int effectId, TimeSpan duration) => inner.Actions.GiveEffectAsync(playerId, effectId, duration);
        public ValueTask ShowEffectAsync(PlayerId playerId, int effectId) => inner.Actions.ShowEffectAsync(playerId, effectId);
        public ValueTask KickAsync(PlayerId playerId, string reason = "") => inner.Actions.KickAsync(playerId, reason);
        public ValueTask MuteAsync(PlayerId playerId, TimeSpan duration) => inner.Actions.MuteAsync(playerId, duration);
        public ValueTask BanAsync(PlayerId playerId, TimeSpan duration, string reason) => inner.Actions.BanAsync(playerId, duration, reason);
    }

    /// <summary>The storage of the fake hotel. Something happens once, just before the first read of one table returns.</summary>
    private sealed class StorageWithAStep(IStorage inner, Type table, Func<Task> step, bool readsOfMany = false) : IStorage
    {
        private bool _done;

        private bool ReadsOfMany => readsOfMany;

        public ITable<TRow> Table<TRow>() where TRow : class, new() => typeof(TRow) == table ? new TableWithAStep<TRow>(inner.Table<TRow>(), this) : inner.Table<TRow>();

        public ValueTask TransactionAsync(Func<IStorage, ValueTask> work) => inner.TransactionAsync(work);

        private async ValueTask StepOnceAsync()
        {
            if (!_done) {
                _done = true;
                await step();
            }
        }

        private sealed class TableWithAStep<TRow>(ITable<TRow> rows, StorageWithAStep owner) : ITable<TRow> where TRow : class, new()
        {
            public async ValueTask<TRow?> GetAsync(params object[] key)
            {
                var row = await rows.GetAsync(key);

                if (!owner.ReadsOfMany) {
                    await owner.StepOnceAsync();
                }

                return row;
            }

            public async ValueTask<IReadOnlyList<TRow>> WhereAsync<TValue>(Expression<Func<TRow, TValue>> column, TValue value, int limit)
            {
                var found = await rows.WhereAsync(column, value, limit);

                if (owner.ReadsOfMany) {
                    await owner.StepOnceAsync();
                }

                return found;
            }

            public ValueTask<IReadOnlyList<TRow>> GetManyAsync(IEnumerable<object> keys) => rows.GetManyAsync(keys);

            public ValueTask<IReadOnlyList<TRow>> RangeAsync<TValue>(Expression<Func<TRow, TValue>> column, TValue from, TValue to, int limit, bool descending = false) =>
                rows.RangeAsync(column, from, to, limit, descending);

            public ValueTask<IReadOnlyList<TRow>> TopAsync<TValue>(Expression<Func<TRow, TValue>> column, int count) => rows.TopAsync(column, count);
            public ValueTask<long> CountAsync() => rows.CountAsync();
            public ValueTask UpsertAsync(TRow row) => rows.UpsertAsync(row);
            public ValueTask<long> AddAsync(Expression<Func<TRow, long>> column, long amount, params object[] key) => rows.AddAsync(column, amount, key);
            public ValueTask<bool> DeleteAsync(params object[] key) => rows.DeleteAsync(key);
        }
    }
}
