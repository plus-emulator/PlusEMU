using System.Buffers.Binary;
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using Dapper;
using Microsoft.Extensions.Logging.Abstractions;
using Plus.Communication.Flash;
using Plus.Communication.Packets;
using Plus.Communication.Packets.Outgoing;
using Plus.Communication.Revisions;
using Plus.Database;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Plus.Core;
using Plus.HabboHotel.Badges;
using Plus.HabboHotel.Campaigns;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Habbicons;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Quests;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.Badges;
using Plus.HabboHotel.Users.Inventory;
using Plus.HabboHotel.Users.Inventory.Badges;
using Plus.HabboHotel.Users.Inventory.Furniture;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Quests.DailyTasks;
using Plus.Plugin;
using Xunit;

namespace Plus.Tests;

/// <summary>Reward tracks against the real revision profiles and the claim write path.</summary>
public class RewardTrackLiveTests
{
    private const string Badge = "ACH_RewardTracksCompleted1";

    [Fact]
    public async Task ConcurrentLoginsKeepEveryPlayersLoadedTrackProgress()
    {
        var database = TrackDatabase();
        var manager = await Manager(database, new BadgeDefinitions());
        var revision = await Profile();
        var clients = Enumerable.Range(1, 1024).Select(id =>
        {
            var client = new TestClient(revision);
            client.SetHabbo(new Habbo { Id = id });

            return client;
        }).ToArray();

        Parallel.ForEach(clients, client => manager.SendTracks(client));
        database.Tables.Clear();

        foreach (var client in clients) {
            manager.SendTracks(client);
            var lists = client.TrackLists();
            Assert.Equal(2, lists.Count);
            Assert.All(lists, list => Assert.Equal(60, Assert.Single(list.Tracks).Points));
        }
    }

    [Fact]
    public async Task WiredScoreMovesOnlyTheNamedCustomWiredTaskOfTheNamedTrack()
    {
        var database = new FakeDatabase();
        database.Tables["FROM reward_tracks"] = Table(
            ("Id", "habboween2026"), ("Theme", "red"), ("SortOrder", 0), ("CampaignId", 1), ("HasPremium", 1),
            ("Boost", 1.2), ("InstantPoints", 0), ("CostDiamonds", 75), ("CostCredits", 75));
        database.Tables["FROM reward_track_tasks"] = Rows(["TrackId", "Id", "ActionType", "Parameter", "Premium", "SortOrder"],
            ["habboween2026", "game1", RewardTrackActions.CustomWiredAction, "", 0, 1],
            ["habboween2026", "scratch_pets", RewardTrackActions.PetRespect, "", 0, 2]);
        database.Tables["FROM reward_track_task_levels"] = Rows(["TrackId", "TaskId", "Level", "RequiredCount", "PointsReward", "Premium"],
            ["habboween2026", "game1", 1, 1, 100, 0],
            ["habboween2026", "scratch_pets", 1, 3, 10, 0]);
        var (client, _, manager) = await Claimer(database, new BadgeDefinitions());

        manager.ProgressWiredTask(client, "introduction", "game1", 1, true);
        manager.ProgressWiredTask(client, "habboween2026", "missing", 1, true);
        manager.ProgressWiredTask(client, "habboween2026", "scratch_pets", 3, true);
        Assert.Empty(client.Sent);
        Assert.Empty(database.Committed);

        manager.ProgressWiredTask(client, "habboween2026", "game1", 1, false);

        Assert.Equal(new uint[] { ServerPacketHeader.RewardTrackProgressComposer }, client.Sent);
        var write = Assert.Single(database.Committed);
        Assert.Contains(write, sql => sql.Contains("INTO users_reward_track_tasks"));
        Assert.Contains(write, sql => sql.Contains("INTO users_reward_tracks"));
    }

    [Fact]
    public async Task LoginSendsTracksToTheVoltClient()
    {
        var client = new TestClient(await Profile());
        client.SetHabbo(new Habbo { Id = 7 });
        var manager = await Manager(new FakeDatabase(), new BadgeDefinitions());

        manager.SendTracks(client);

        Assert.Equal(new uint[] { ServerPacketHeader.RewardTracksComposer }, client.Sent);
    }

    [Fact]
    public async Task SendTracksReadsTheInjectedClockOnceAtANonUtcOffset()
    {
        var clock = new CountingClock(new DateTimeOffset(2025, 1, 1, 12, 0, 0, TimeSpan.FromHours(5)));
        var client = new TestClient(await Profile());
        client.SetHabbo(new Habbo { Id = 7 });
        var manager = new RewardTrackManager(NullLogger<RewardTrackManager>.Instance, new FakeDatabase(), new BadgeDefinitions(), clock, new FakeCampaigns(Live()));
        await manager.Start();
        clock.Reads = 0;

        manager.SendTracks(client);

        Assert.Equal(1, clock.Reads);
        Assert.Equal(new uint[] { ServerPacketHeader.RewardTracksComposer }, client.Sent);
    }

    [Fact]
    public async Task BadgePrizeIsGrantedInTheClaimTransaction()
    {
        var database = TrackDatabase();
        var (client, habbo, manager) = await Claimer(database, new BadgeDefinitions(Badge));

        await manager.Claim(client, "introduction", "track_champ");

        var write = Assert.Single(database.Committed);
        Assert.Contains(write, sql => sql.Contains("INTO users_reward_track_prizes"));
        Assert.Contains(write, sql => sql.Contains("INTO user_badges"));
        Assert.True(Assert.IsType<InventoryComponent>(habbo.Inventory).Badges.HasBadge(Badge));
        Assert.Equal(RewardTrackResults.Ok, client.ClaimResult());
        Assert.True(client.Sent.IndexOf(ServerPacketHeader.RewardTrackClaimResultComposer) > client.Sent.IndexOf(ServerHeader(client, ServerPacketHeader.BadgesComposer)));
    }

    [Fact]
    public async Task PrizeWithoutABadgeDefinitionIsRejectedAndStaysClaimable()
    {
        var database = TrackDatabase();
        var badges = new BadgeDefinitions();
        var (client, habbo, manager) = await Claimer(database, badges);

        await manager.Claim(client, "introduction", "track_champ");

        Assert.Equal(RewardTrackResults.Unknown, client.ClaimResult());
        Assert.Empty(database.Committed);
        Assert.False(Assert.IsType<InventoryComponent>(habbo.Inventory).Badges.HasBadge(Badge));

        badges.Add(Badge);
        await manager.Claim(client, "introduction", "track_champ");
        Assert.Equal(RewardTrackResults.Ok, client.ClaimResult());
        Assert.Single(database.Committed);
    }

    [Fact]
    public async Task BadgeLimitedToARightIsNotGrantedWithoutIt()
    {
        var database = TrackDatabase();
        var (client, habbo, manager) = await Claimer(database, new BadgeDefinitions((Badge, "badge_staff")));

        await manager.Claim(client, "introduction", "track_champ");

        Assert.Equal(RewardTrackResults.Unknown, client.ClaimResult());
        Assert.Empty(database.Committed);
        Assert.False(Assert.IsType<InventoryComponent>(habbo.Inventory).Badges.HasBadge(Badge));
    }

    [Fact]
    public async Task FailedBadgeWriteCommitsNothingAndTheClaimCanBeRetried()
    {
        var database = TrackDatabase();
        database.FailOn = "INTO user_badges";
        var (client, habbo, manager) = await Claimer(database, new BadgeDefinitions(Badge));

        await manager.Claim(client, "introduction", "track_champ");

        Assert.Equal(RewardTrackResults.Unknown, client.ClaimResult());
        Assert.Empty(database.Committed);
        Assert.Equal(1, database.RolledBack);
        Assert.False(Assert.IsType<InventoryComponent>(habbo.Inventory).Badges.HasBadge(Badge));
        Assert.DoesNotContain(ServerHeader(client, ServerPacketHeader.BadgesComposer), client.Sent);

        database.FailOn = null;
        await manager.Claim(client, "introduction", "track_champ");
        Assert.Equal(RewardTrackResults.Ok, client.ClaimResult());
        Assert.True(habbo.Inventory.Badges.HasBadge(Badge));
    }

    [Fact]
    public async Task FurniPrizeIsDeliveredToTheInventoryInTheClaimTransaction()
    {
        var database = TrackDatabase(1, "1534", 2);
        var (client, habbo, manager) = await Claimer(database, new BadgeDefinitions(), new FurniDefinitions(Sofa()));

        await manager.Claim(client, "introduction", "track_champ");

        Assert.Equal(RewardTrackResults.Ok, client.ClaimResult());
        var write = Assert.Single(database.Committed);
        Assert.Contains(write, sql => sql.Contains("INTO users_reward_track_prizes"));
        Assert.Equal(2, write.Count(sql => sql.Contains("INSERT INTO `items`")));
        Assert.True(habbo.Inventory!.Furniture.HasItem(NewItemId));
        Assert.Contains(ServerHeader(client, ServerPacketHeader.FurniListNotificationComposer), client.Sent);
        Assert.Contains(ServerHeader(client, ServerPacketHeader.FurniListUpdateComposer), client.Sent);
    }

    [Fact]
    public async Task WallFurniPrizeIsDeliveredByItsWallSprite()
    {
        var database = TrackDatabase(0, "4001", 1);
        var poster = new ItemDefinition { Id = 78, SpriteId = 4001, ItemName = "poster", Type = ItemType.Wall, ProductType = "i" };
        var (client, habbo, manager) = await Claimer(database, new BadgeDefinitions(), new FurniDefinitions(Sofa(), poster));

        await manager.Claim(client, "introduction", "track_champ");

        Assert.Equal(RewardTrackResults.Ok, client.ClaimResult());
        Assert.Equal(78u, habbo.Inventory!.Furniture.Wall[NewItemId].Definition.Id);
    }

    [Fact]
    public async Task FurniPrizeWithoutADefinitionIsUnknownAndStoresNothing()
    {
        var database = TrackDatabase(1, "9999", 1);
        var (client, habbo, manager) = await Claimer(database, new BadgeDefinitions(), new FurniDefinitions(Sofa()));

        await manager.Claim(client, "introduction", "track_champ");

        Assert.Equal(RewardTrackResults.Unknown, client.ClaimResult());
        Assert.Empty(database.Committed);
        Assert.Empty(habbo.Inventory!.Furniture.AllItems);
    }

    [Fact]
    public async Task FailedFurniWriteStoresNoClaimAndTheRetryGrantsOnce()
    {
        var database = TrackDatabase(1, "1534", 1);
        database.FailOn = "INSERT INTO `items`";
        var (client, habbo, manager) = await Claimer(database, new BadgeDefinitions(), new FurniDefinitions(Sofa()));

        await manager.Claim(client, "introduction", "track_champ");

        Assert.Equal(RewardTrackResults.Unknown, client.ClaimResult());
        Assert.Empty(database.Committed);
        Assert.Equal(1, database.RolledBack);
        Assert.Empty(habbo.Inventory!.Furniture.AllItems);

        database.FailOn = null;
        await manager.Claim(client, "introduction", "track_champ");
        Assert.Equal(RewardTrackResults.Ok, client.ClaimResult());

        await manager.Claim(client, "introduction", "track_champ");
        Assert.Equal(RewardTrackResults.AlreadyClaimed, client.ClaimResult());
        var write = Assert.Single(database.Committed);
        Assert.Single(write, sql => sql.Contains("INSERT INTO `items`"));
    }

    [Fact]
    public async Task ActivityPointPrizeAddsItsCurrencyInTheClaimTransaction()
    {
        var database = TrackDatabase(8, "104", 100);
        var (client, habbo, manager) = await Claimer(database, new BadgeDefinitions());

        await manager.Claim(client, "introduction", "track_champ");

        Assert.Equal(RewardTrackResults.Ok, client.ClaimResult());
        var write = Assert.Single(database.Committed);
        Assert.Contains(write, sql => sql.Contains("INTO users_reward_track_prizes"));
        Assert.Contains(write, sql => sql.Contains("INTO user_currencies"));
        Assert.Equal(100, habbo.Currencies[104]);
        Assert.Contains(ServerHeader(client, ServerPacketHeader.HabboActivityPointNotificationComposer), client.Sent);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(104)]
    public async Task FullWalletLeavesTheCurrencyPrizeClaimable(int currency)
    {
        var database = TrackDatabase(8, currency.ToString(System.Globalization.CultureInfo.InvariantCulture), 5);
        var (client, habbo, manager) = await Claimer(database, new BadgeDefinitions());

        if (currency == -1) {
            habbo.Credits = int.MaxValue;
        }
        else {
            habbo.Currencies[currency] = int.MaxValue;
        }

        await manager.Claim(client, "introduction", "track_champ");

        Assert.Equal(RewardTrackResults.Unknown, client.ClaimResult());
        Assert.Empty(database.Committed);
        Assert.Equal(int.MaxValue, currency == -1 ? habbo.Credits : habbo.Currencies[currency]);

        if (currency == -1) {
            habbo.Credits -= 5;
        }
        else {
            habbo.Currencies[currency] -= 5;
        }

        await manager.Claim(client, "introduction", "track_champ");

        Assert.Equal(RewardTrackResults.Ok, client.ClaimResult());
        Assert.Single(database.Committed);
        Assert.Equal(int.MaxValue, currency == -1 ? habbo.Credits : habbo.Currencies[currency]);
    }

    [Fact]
    public async Task CreditPrizeAddsCreditsInTheClaimTransaction()
    {
        var database = TrackDatabase(8, "-1", 5);
        var (client, habbo, manager) = await Claimer(database, new BadgeDefinitions());

        await manager.Claim(client, "introduction", "track_champ");

        Assert.Equal(RewardTrackResults.Ok, client.ClaimResult());
        Assert.Contains(Assert.Single(database.Committed), sql => sql.Contains("UPDATE users SET credits"));
        Assert.Equal(5, habbo.Credits);
        Assert.Contains(ServerHeader(client, ServerPacketHeader.CreditBalanceComposer), client.Sent);
    }

    [Fact]
    public async Task HabbiconPrizeIsOwnedInTheClaimTransaction()
    {
        var database = TrackDatabase(12, "32", 1);
        var habbicons = new HabbiconGrants();
        var (client, _, manager) = await Claimer(database, new BadgeDefinitions(), habbicons: habbicons);

        await manager.Claim(client, "introduction", "track_champ");

        Assert.Equal(RewardTrackResults.Ok, client.ClaimResult());
        Assert.Equal(new[] { 32 }, habbicons.Granted);
        var write = Assert.Single(database.Committed);
        Assert.Contains(write, sql => sql.Contains("INTO users_reward_track_prizes"));
        Assert.Contains(write, sql => sql.Contains("INTO users_habbicons"));
        Assert.Contains(ServerHeader(client, ServerPacketHeader.UserHabbiconStatusChangedComposer), client.Sent);
    }

    [Fact]
    public async Task RejectedHabbiconStoresNoClaim()
    {
        var database = TrackDatabase(12, "32", 1);
        var (client, _, manager) = await Claimer(database, new BadgeDefinitions(), habbicons: new HabbiconGrants { Reject = true });

        await manager.Claim(client, "introduction", "track_champ");

        Assert.Equal(RewardTrackResults.Unknown, client.ClaimResult());
        Assert.Empty(database.Committed);
        Assert.DoesNotContain(ServerHeader(client, ServerPacketHeader.UserHabbiconStatusChangedComposer), client.Sent);
    }

    [Fact]
    public async Task PetPrizeDeliversTheNewestPackageOfItsPetTypeHoldingThePrizeFigure()
    {
        var database = TrackDatabase(10, "1", 1, "1 0 ABABAB");
        var (client, habbo, manager) = await Claimer(database, new BadgeDefinitions(), new FurniDefinitions(Sofa(), Nest(),
            Package(80, "newbie_present", 45508, 1),
            Package(81, "newbie_cat_package", 75424, 1),
            Package(82, "newbie_crocodile_package", 75424, 2),
            Package(83, "newbie_cat_package_copy", 75424, 1)));

        await manager.Claim(client, "introduction", "track_champ");

        Assert.Equal(RewardTrackResults.Ok, client.ClaimResult());
        var write = Assert.Single(database.Committed);
        Assert.Contains(write, sql => sql.Contains("INTO users_reward_track_prizes"));
        Assert.Single(write, sql => sql.Contains("INSERT INTO `items`"));
        var package = habbo.Inventory!.Furniture.Floor[NewItemId];
        Assert.Equal(81u, package.Definition.Id);
        Assert.Equal("1 0 ABABAB", package.ExtraData.Serialize());
        Assert.Contains(ServerHeader(client, ServerPacketHeader.FurniListNotificationComposer), client.Sent);
        Assert.Contains(ServerHeader(client, ServerPacketHeader.FurniListUpdateComposer), client.Sent);
    }

    [Fact]
    public async Task PetPrizeWithoutAPackageForItsPetTypeIsUnknownAndStoresNothing()
    {
        var database = TrackDatabase(10, "3", 1, "3 0 FFFFFF");
        var withoutItsFurni = new ItemDefinition
        {
            Id = 84,
            SpriteId = 55842,
            ItemName = "horse_dye_17",
            Type = ItemType.Floor,
            ProductType = "s",
            PetPackage = new PetPackage(3, "Lime")
        };
        var (client, habbo, manager) = await Claimer(database, new BadgeDefinitions(),
            new FurniDefinitions(Sofa(), Nest(), Package(81, "newbie_cat_package", 75424, 1), withoutItsFurni));

        await manager.Claim(client, "introduction", "track_champ");

        Assert.Equal(RewardTrackResults.Unknown, client.ClaimResult());
        Assert.Empty(database.Committed);
        Assert.Empty(habbo.Inventory!.Furniture.AllItems);
    }

    [Fact]
    public async Task BotPrizeDeliversTheBotOfThePresetWithItsFigure()
    {
        var database = TrackDatabase(6, "GENERIC", 1, RobbieFigure);
        database.Tables["FROM catalog_bot_presets"] = Rows(["Id", "Name", "Figure", "Gender", "Motto", "AiType"],
            [3570u, "Skye", "hr-9534-39.hd-600-1", "F", "Serves drinks", "bartender"],
            [3568u, "Frank", "hd-180-1", "M", "Another generic bot", "generic"],
            [3569u, "Robbie", RobbieFigure, "M", "Can talk, walk, dance and dress up", "generic"]);
        var (client, habbo, manager) = await Claimer(database, new BadgeDefinitions());

        await manager.Claim(client, "introduction", "track_champ");

        Assert.Equal(RewardTrackResults.Ok, client.ClaimResult());
        var write = Assert.Single(database.Committed);
        Assert.Contains(write, sql => sql.Contains("INTO users_reward_track_prizes"));
        Assert.Single(write, sql => sql.Contains("INSERT INTO bots"));
        var bot = Assert.Single(habbo.Inventory!.Bots.Bots.Values);
        Assert.Equal((int)NewItemId, bot.Id);
        Assert.Equal(("Robbie", "M", RobbieFigure, "Can talk, walk, dance and dress up"), (bot.Name, bot.Gender, bot.Figure, bot.Motto));
        Assert.Contains(ServerHeader(client, ServerPacketHeader.BotInventoryComposer), client.Sent);
        Assert.Contains(ServerHeader(client, ServerPacketHeader.FurniListNotificationComposer), client.Sent);
    }

    [Fact]
    public async Task BotPrizeWithAnUnknownFigureTakesTheFirstPresetOfItsAiType()
    {
        var database = TrackDatabase(6, "GENERIC", 1, "hd-190-1.ch-210-66");
        database.Tables["FROM catalog_bot_presets"] = Rows(["Id", "Name", "Figure", "Gender", "Motto", "AiType"],
            [3570u, "Skye", "hr-9534-39.hd-600-1", "F", "Serves drinks", "bartender"],
            [3569u, "Robbie", RobbieFigure, "M", "Can talk, walk, dance and dress up", "generic"],
            [3571u, "Frank", "hd-180-1", "M", "Another generic bot", "generic"]);
        var (client, habbo, manager) = await Claimer(database, new BadgeDefinitions());

        await manager.Claim(client, "introduction", "track_champ");

        Assert.Equal(RewardTrackResults.Ok, client.ClaimResult());
        var bot = Assert.Single(habbo.Inventory!.Bots.Bots.Values);
        Assert.Equal(("Robbie", "M", "hd-190-1.ch-210-66"), (bot.Name, bot.Gender, bot.Figure));
    }

    [Fact]
    public async Task BotPrizeWithoutAPresetOfItsAiTypeIsUnknownAndStoresNothing()
    {
        var database = TrackDatabase(6, "GENERIC", 1, RobbieFigure);
        database.Tables["FROM catalog_bot_presets"] = Rows(["Id", "Name", "Figure", "Gender", "Motto", "AiType"],
            [3570u, "Skye", "hr-9534-39.hd-600-1", "F", "Serves drinks", "bartender"]);
        var (client, habbo, manager) = await Claimer(database, new BadgeDefinitions());

        await manager.Claim(client, "introduction", "track_champ");

        Assert.Equal(RewardTrackResults.Unknown, client.ClaimResult());
        Assert.Empty(database.Committed);
        Assert.Empty(habbo.Inventory!.Bots.Bots);
    }

    [Theory]
    [InlineData("live", 1)]
    [InlineData("disabled", 0)]
    [InlineData("upcoming", 0)]
    [InlineData("ended", 0)]
    [InlineData("missing", 0)]
    public async Task ATrackIsSentOnlyWhileItsCampaignIsLive(string status, int expected)
    {
        var (client, _, manager) = await Claimer(TrackDatabase(), new BadgeDefinitions(), campaigns: new FakeCampaigns(Window(status)));

        manager.SendTracks(client);

        var list = Assert.Single(client.TrackLists());
        Assert.Equal(expected, list.Tracks.Count);
        Assert.False(list.Reload);
    }

    [Fact]
    public async Task ProgressCountsOnlyWhileTheCampaignIsLive()
    {
        var database = TaskDatabase();
        var campaigns = new FakeCampaigns(Disabled());
        var (client, _, manager) = await Claimer(database, new BadgeDefinitions(), campaigns: campaigns);

        manager.Progress(client, RewardTrackActions.Wave);
        manager.ProgressWiredTask(client, "introduction", "game1", 1, true);

        Assert.Empty(client.Sent);
        Assert.Empty(database.Committed);

        campaigns.Book = new CampaignBook([Live()]);
        manager.Progress(client, RewardTrackActions.Wave);
        manager.ProgressWiredTask(client, "introduction", "game1", 1, true);

        Assert.Equal(new uint[] { ServerPacketHeader.RewardTrackProgressComposer, ServerPacketHeader.RewardTrackProgressComposer }, client.Sent);
        Assert.Equal(2, database.Committed.Count);
    }

    [Fact]
    public async Task AClaimAfterTheCampaignEndsIsUnknownAndWritesNothing()
    {
        var database = TrackDatabase();
        var (client, habbo, manager) = await Claimer(database, new BadgeDefinitions(Badge), campaigns: new FakeCampaigns(Window("ended")));

        await manager.Claim(client, "introduction", "track_champ");

        Assert.Equal(RewardTrackResults.Unknown, client.ClaimResult());
        Assert.Empty(database.Committed);
        Assert.False(Assert.IsType<InventoryComponent>(habbo.Inventory).Badges.HasBadge(Badge));
    }

    [Fact]
    public async Task AClaimTheLockedCampaignRowRefusesCommitsNothingAndStaysClaimable()
    {
        var database = TrackDatabase();
        var campaigns = new FakeCampaigns(Live()) { RowIsLive = false };
        var (client, habbo, manager) = await Claimer(database, new BadgeDefinitions(Badge), campaigns: campaigns);

        await manager.Claim(client, "introduction", "track_champ");

        Assert.Equal(RewardTrackResults.Unknown, client.ClaimResult());
        Assert.Empty(database.Committed);
        Assert.False(Assert.IsType<InventoryComponent>(habbo.Inventory).Badges.HasBadge(Badge));
        Assert.Equal([new CampaignId(1)], campaigns.Locked);

        campaigns.RowIsLive = true;
        await manager.Claim(client, "introduction", "track_champ");

        Assert.Equal(RewardTrackResults.Ok, client.ClaimResult());
        Assert.Single(database.Committed);
    }

    [Fact]
    public async Task PremiumIsNotSoldAfterTheCampaignEnds()
    {
        var database = TrackDatabase();
        var (client, habbo, manager) = await Claimer(database, new BadgeDefinitions(), campaigns: new FakeCampaigns(Window("ended")));
        habbo.Credits = 100;

        manager.PurchasePremium(client, "introduction");

        Assert.Empty(database.Committed);
        Assert.Equal(100, habbo.Credits);
        Assert.Equal(new uint[] { ServerPacketHeader.RewardTrackPremiumPurchaseResultComposer }, client.Sent);
    }

    [Fact]
    public async Task PremiumTheLockedCampaignRowRefusesTakesNoCurrency()
    {
        var database = TrackDatabase();
        var campaigns = new FakeCampaigns(Live()) { RowIsLive = false };
        var (client, habbo, manager) = await Claimer(database, new BadgeDefinitions(), campaigns: campaigns);
        habbo.Credits = 100;

        manager.PurchasePremium(client, "introduction");

        Assert.Equal(RewardTrackResults.Unknown, client.PremiumResult());
        Assert.Empty(database.Committed);
        Assert.Equal(100, habbo.Credits);
        Assert.Equal([new CampaignId(1)], campaigns.Locked);
    }

    [Fact]
    public async Task ReloadDefinitionsShowsNewTasksAndKeepsProgressMadeOnline()
    {
        var database = TaskDatabase();
        var (client, _, manager) = await Claimer(database, new BadgeDefinitions());
        manager.Progress(client, RewardTrackActions.Wave);
        database.Tables["FROM reward_track_tasks"] = Rows(["TrackId", "Id", "ActionType", "Parameter", "Premium", "SortOrder"],
            ["introduction", "wave", RewardTrackActions.Wave, "", 0, 1],
            ["introduction", "game1", RewardTrackActions.CustomWiredAction, "", 0, 2],
            ["introduction", "dance", RewardTrackActions.Dance, "", 0, 3]);

        await manager.ReloadDefinitions();
        manager.SendTracks(client);

        var track = Assert.Single(client.TrackLists()[^1].Tracks);
        Assert.Equal(["wave", "game1", "dance"], track.Tasks);
        Assert.Equal(70, track.Points);
    }

    [Fact]
    public async Task DisablingTheCampaignSendsEveryOnlinePlayerTheListWithoutTheTrack()
    {
        var hotel = await Hotel(TrackDatabase(), Live());
        var other = await hotel.Online(8);

        await hotel.Campaigns.Save(Schedule(hotel.Campaigns.Book, new CampaignWindow(false, null, null)), new CampaignActor.Rcon());

        foreach (var client in new[] { hotel.Client, other }) {
            var list = Assert.Single(client.TrackLists());
            Assert.True(list.Reload);
            Assert.Empty(list.Tracks);
        }
    }

    [Fact]
    public async Task ReEnablingTheCampaignBringsTheTrackBackWithItsPoints()
    {
        var hotel = await Hotel(TrackDatabase(), Live());

        await hotel.Campaigns.Save(Schedule(hotel.Campaigns.Book, new CampaignWindow(false, null, null)), new CampaignActor.Rcon());
        await hotel.Campaigns.Save(Schedule(hotel.Campaigns.Book, new CampaignWindow(true, null, null)), new CampaignActor.Rcon());

        var lists = hotel.Client.TrackLists();
        Assert.Equal(2, lists.Count);
        var track = Assert.Single(lists[1].Tracks);
        Assert.Equal(("introduction", 60), (track.Id, track.Points));
        Assert.True(lists[1].Reload);
    }

    [Fact]
    public async Task AChangeToACampaignWithoutATrackSendsNothing()
    {
        var quests = new Campaign(new CampaignId(2), Code("dec26_games"), "Games", Campaign.HotelOwner, new(true, null, null), CampaignPromo.None,
            CampaignContent.Quests, 1, null, FixedTimeProvider.Epoch);
        var hotel = await Hotel(TrackDatabase(), Live(), quests);

        await hotel.Campaigns.Save(new(quests.Code, 1, "Games", new(false, null, null), CampaignPromo.None), new CampaignActor.Rcon());

        Assert.Empty(hotel.Client.Sent);
    }

    [Fact]
    public async Task AContentChangeReloadsTheTracksBeforeTheyAreSent()
    {
        var database = TaskDatabase();
        var hotel = await Hotel(database, Live());

        await hotel.Campaigns.EditContent(Code("introduction"), 1, new CampaignActor.Rcon(), CampaignContent.RewardTrack, (_, _) =>
        {
            database.Tables["FROM reward_track_tasks"] = Rows(["TrackId", "Id", "ActionType", "Parameter", "Premium", "SortOrder"],
                ["introduction", "dance", RewardTrackActions.Dance, "", 0, 1]);

            return Task.FromResult(new ContentWriteOutcome(true));
        });

        var list = Assert.Single(hotel.Client.TrackLists());
        Assert.Equal(["dance"], Assert.Single(list.Tracks).Tasks);
        Assert.True(list.Reload);
    }

    [Fact]
    public async Task TheCampaignEndingOnItsOwnSendsTheListWithoutTheTrack()
    {
        var end = FixedTimeProvider.Epoch.AddMinutes(1);
        var hotel = await Hotel(TrackDatabase(), Live() with { Window = new(true, null, end) });

        hotel.Clock.Advance(TimeSpan.FromMinutes(1));
        await hotel.Told();

        var list = Assert.Single(hotel.Client.TrackLists());
        Assert.Empty(list.Tracks);
        Assert.True(list.Reload);
    }

    [Fact]
    public async Task ReloadingTheCampaignsAfterATrackMovedInSqlSendsTheNewList()
    {
        var database = TrackDatabase();
        var hidden = Disabled() with { Id = new CampaignId(2), Code = Code("hidden") };
        var hotel = await Hotel(database, Live(), hidden);
        database.Tables["FROM reward_tracks"].Rows[0]["CampaignId"] = 2;

        await hotel.Campaigns.Reload();

        var list = Assert.Single(hotel.Client.TrackLists());
        Assert.Empty(list.Tracks);
        Assert.True(list.Reload);
    }

    [Fact]
    public async Task APlayerWhoseSendFailsDoesNotStopTheListForTheOthers()
    {
        var hotel = await Hotel(TrackDatabase(), Live());
        var other = await hotel.Online(8);
        hotel.Client.FailSends = true;

        await hotel.Campaigns.Save(Schedule(hotel.Campaigns.Book, new CampaignWindow(false, null, null)), new CampaignActor.Rcon());

        var list = Assert.Single(other.TrackLists());
        Assert.Empty(list.Tracks);
    }

    [Fact]
    public async Task TheProductionScanBuildsCampaignsWithTheRewardTrackListener()
    {
        var services = new ServiceCollection();
        services.AddSingleton(EditorTestSupport.UntouchableDatabase());
        services.AddSingleton(CatalogSnapshotTestSupport.Proxy<Plus.Core.Settings.ISettingsManager>((_, _) => null));
        services.AddSingleton<IGameClientManager>(DailyTaskTests.ClientList.Create([]));
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        var gameAssembly = typeof(RewardTrackManager).Assembly;
        Plus.Program.AddAssignableTo<IStartable>(services, gameAssembly);
        Plus.Program.AddAssignableTo<IDailyTaskStore>(services, gameAssembly);
        Plus.Program.AddAssignableTo<ICampaignStore>(services, gameAssembly);
        Plus.Program.AddAssignableTo<ICampaignListener>(services, gameAssembly);
        using var provider = services.BuildServiceProvider();

        var campaigns = Assert.Single(provider.GetServices<ICampaigns>());
        var tracks = provider.GetRequiredService<IRewardTrackManager>();
        var listener = Assert.Single(provider.GetServices<ICampaignListener>().OfType<RewardTrackCampaignListener>());

        Assert.Same(tracks, provider.GetRequiredService<RewardTrackManager>());
        Assert.Same(campaigns, provider.GetRequiredService<Plus.HabboHotel.Campaigns.Campaigns>());
        await listener.CampaignsChanged(new CampaignChange(CampaignBook.Empty, CampaignBook.Empty, [], [], CampaignContent.None));
    }

    private static Campaign Live() => new(new CampaignId(1), Code("introduction"), "Introduction", Campaign.HotelOwner, new(true, null, null), CampaignPromo.None,
        CampaignContent.RewardTrack, 1, null, FixedTimeProvider.Epoch);

    private static Campaign Disabled() => Live() with { Window = new(false, null, null) };

    private static Campaign[] Window(string status) => status switch
    {
        "live" => [Live() with { Window = new(true, FixedTimeProvider.Epoch, FixedTimeProvider.Epoch.AddDays(1)) }],
        "disabled" => [Disabled()],
        "upcoming" => [Live() with { Window = new(true, FixedTimeProvider.Epoch.AddTicks(1), null) }],
        "ended" => [Live() with { Window = new(true, null, FixedTimeProvider.Epoch) }],
        _ => [],
    };

    private static CampaignCode Code(string text) => CampaignCode.TryParse(text, out var code) ? code : throw new ArgumentException(text);

    private static CampaignScheduleEdit Schedule(CampaignBook book, CampaignWindow window)
    {
        var campaign = book.Find(Code("introduction"))!;

        return new(campaign.Code, campaign.Revision, campaign.Name, window, campaign.Promo);
    }

    /// <summary>The introduction track with a wave task worth 10 points and a custom Wired task, with the player at 60 points.</summary>
    private static FakeDatabase TaskDatabase()
    {
        var database = TrackDatabase();
        database.Tables["FROM reward_track_tasks"] = Rows(["TrackId", "Id", "ActionType", "Parameter", "Premium", "SortOrder"],
            ["introduction", "wave", RewardTrackActions.Wave, "", 0, 1],
            ["introduction", "game1", RewardTrackActions.CustomWiredAction, "", 0, 2]);
        database.Tables["FROM reward_track_task_levels"] = Rows(["TrackId", "TaskId", "Level", "RequiredCount", "PointsReward", "Premium"],
            ["introduction", "wave", 1, 1, 10, 0],
            ["introduction", "game1", 1, 1, 100, 0]);

        return database;
    }

    /// <summary>A hotel with the real campaign schedule, the reward track listener and one online player.</summary>
    private static async Task<OnlineHotel> Hotel(FakeDatabase database, params Campaign[] campaigns)
    {
        var clock = new FakeTimeProvider(FixedTimeProvider.Epoch);
        var clients = new List<GameClient>();
        RewardTrackManager? manager = null;
        var services = new ServiceCollection();
        services.AddSingleton<IGameClientManager>(DailyTaskTests.ClientList.Create(clients));
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddSingleton(_ => manager!);
        var told = new ToldListener();
        var schedule = new Plus.HabboHotel.Campaigns.Campaigns(new MemoryCampaignStore(campaigns), [new RewardTrackCampaignListener(services.BuildServiceProvider()), told], clock,
            NullLogger<Plus.HabboHotel.Campaigns.Campaigns>.Instance);
        manager = new RewardTrackManager(NullLogger<RewardTrackManager>.Instance, database, new BadgeDefinitions(), clock, schedule, itemFactory: new ItemFactory());
        await schedule.Start();
        await manager.Start();
        var hotel = new OnlineHotel(schedule, manager, clients, clock, told);
        await hotel.Online(7);
        hotel.Client.Sent.Clear();
        hotel.Client.ClearBodies();

        return hotel;
    }

    private sealed record OnlineHotel(Plus.HabboHotel.Campaigns.Campaigns Campaigns, RewardTrackManager Tracks, List<GameClient> Clients, FakeTimeProvider Clock,
        ToldListener Listeners)
    {
        public TestClient Client => (TestClient)Clients[0];

        public async Task<TestClient> Online(int userId)
        {
            var client = new TestClient(await Profile());
            client.SetHabbo(new Habbo { Id = userId, Username = "player" + userId, Access = UserAccess.Empty });
            Clients.Add(client);

            return client;
        }

        /// <summary>Waits until the reward track listener has handled the next change.</summary>
        public Task Told() => Listeners.Next();
    }

    /// <summary>Runs after the reward track listener, so a change it has seen is one the tracks have handled.</summary>
    private sealed class ToldListener : ICampaignListener
    {
        private readonly System.Threading.Channels.Channel<CampaignChange> _changes = System.Threading.Channels.Channel.CreateUnbounded<CampaignChange>();

        public Task CampaignsChanged(CampaignChange change) => _changes.Writer.WriteAsync(change).AsTask();

        public async Task Next() => await _changes.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
    }

    private sealed class FakeCampaigns(params Campaign[] campaigns) : ICampaigns
    {
        public CampaignBook Book { get; set; } = new(campaigns);
        public bool RowIsLive { get; set; } = true;
        public List<CampaignId?> Locked { get; } = [];

        public bool LockLive(CampaignId? id, DateTimeOffset now, IDbConnection connection, IDbTransaction transaction)
        {
            Assert.NotNull(transaction);
            Locked.Add(id);

            return RowIsLive && Book.IsLive(id, now);
        }

        public Task<CampaignEditResult> Save(CampaignScheduleEdit edit, CampaignActor actor) => throw new NotSupportedException();
        public Task<CampaignEditResult> Delete(CampaignCode code, int revision, CampaignActor actor) => throw new NotSupportedException();
        public Task<CampaignEditResult> EditContent(CampaignCode code, int revision, CampaignActor actor, CampaignContent kind,
            Func<Campaign, CampaignTransaction, Task<ContentWriteOutcome>> write) => throw new NotSupportedException();
        public Task<CampaignEditResult> Ensure(CampaignCode code, string name, CampaignWindow window, string owner) => throw new NotSupportedException();
        public Task Reload() => throw new NotSupportedException();
    }

    private sealed class MemoryCampaignStore(IEnumerable<Campaign> rows) : ICampaignStore
    {
        private readonly Dictionary<CampaignCode, Campaign> _rows = rows.ToDictionary(row => row.Code);

        public Task<IReadOnlyList<Campaign>> LoadAll() => Task.FromResult<IReadOnlyList<Campaign>>(_rows.Values.OrderBy(row => row.Id.Value).ToArray());

        public async Task<CampaignEditResult> Change(CampaignCode code, int revision, CampaignAudit audit, CampaignScheduleEdit? schedule,
            Func<Campaign, CampaignTransaction, Task<ContentWriteOutcome>>? content)
        {
            var stored = _rows[code];

            if (stored.Revision != revision) {
                return new(CampaignEditError.Conflict, stored);
            }

            var changed = stored with { Revision = revision + 1, Window = schedule?.Window ?? stored.Window };

            if (content != null && !(await content(changed, new CampaignTransaction(null!, null!))).Ok) {
                return new(CampaignEditError.ContentInvalid, null);
            }

            _rows[code] = changed;

            return new(CampaignEditError.None, changed);
        }

        public bool LockLive(CampaignId id, DateTimeOffset now, IDbConnection connection, IDbTransaction transaction) =>
            _rows.Values.Any(row => row.Id == id && row.Window.StatusAt(now) == CampaignStatus.Live);

        public Task<CampaignEditResult> Create(CampaignScheduleEdit edit, string owner, CampaignAudit audit) => throw new NotSupportedException();
        public Task<CampaignEditResult> Delete(CampaignCode code, int revision, CampaignAudit audit, Func<Campaign, bool> mayDelete) => throw new NotSupportedException();
    }

    private const uint NewItemId = 9001;

    private const string RobbieFigure = "hr-3020-34.hd-3091-2.ch-225-92.lg-3058-100.sh-3089-1338.ca-3084-78-108.wa-2005";

    private static ItemDefinition Nest() => new() { Id = 79, SpriteId = 3897, ItemName = "newbie_nest", Type = ItemType.Floor, ProductType = "s" };

    private static ItemDefinition Package(uint id, string name, int revision, int petType) => new()
    {
        Id = id,
        SpriteId = (int)id + 18000,
        ItemName = name,
        Type = ItemType.Floor,
        ProductType = "s",
        Revision = revision,
        PetPackage = new PetPackage(petType, "newbie_nest")
    };

    private static ItemDefinition Sofa() => new() { Id = 77, SpriteId = 1534, ItemName = "club_sofa", Type = ItemType.Floor, ProductType = "s" };

    private static uint ServerHeader(TestClient client, uint internalId) => Assert.IsType<Plus.Communication.Revisions.Revision>(client.Revision).InternalIdToOutgoingIdMapping[internalId];

    private static Task<Revision> Profile() => Task.FromResult(new RevisionsCache().InternalRevision);

    private static async Task<RewardTrackManager> Manager(FakeDatabase database, IBadgeManager badges, IItemDataManager? items = null, IHabbiconService? habbicons = null,
        ICampaigns? campaigns = null)
    {
        var manager = new RewardTrackManager(NullLogger<RewardTrackManager>.Instance, database, badges, new FixedTimeProvider(FixedTimeProvider.Epoch),
            campaigns ?? new FakeCampaigns(Live()), items: items, itemFactory: new ItemFactory(), habbicons: habbicons);
        await manager.Start();

        return manager;
    }

    private static async Task<(TestClient Client, Habbo Habbo, RewardTrackManager Manager)> Claimer(FakeDatabase database, IBadgeManager badges,
        IItemDataManager? items = null, IHabbiconService? habbicons = null, ICampaigns? campaigns = null)
    {
        var client = new TestClient(await Profile());
        var habbo = new Habbo
        {
            Id = 7,
            Username = "player",
            Access = UserAccess.Empty,
            Inventory = new InventoryComponent { Badges = new BadgesInventoryComponent(new()), Furniture = new FurnitureInventoryComponent([], []) }
        };
        client.SetHabbo(habbo);

        return (client, habbo, await Manager(database, badges, items, habbicons, campaigns));
    }

    /// <summary>The introduction track's champ prize, with the player 10 points past it.</summary>
    private static FakeDatabase TrackDatabase() => TrackDatabase(4, Badge, 1);

    /// <summary>A track with one prize named track_champ, worth 50 points, with the player 10 points past it.</summary>
    private static FakeDatabase TrackDatabase(int productType, string rewardType, int amount, string extraParams = "")
    {
        var database = new FakeDatabase();
        database.Tables["FROM reward_tracks"] = Table(
            ("Id", "introduction"), ("Theme", "blue"), ("SortOrder", 0), ("CampaignId", 1), ("HasPremium", 1),
            ("Boost", 1.0), ("InstantPoints", 0), ("CostDiamonds", 0), ("CostCredits", 25));
        database.Tables["FROM reward_track_prizes"] = Table(
            ("TrackId", "introduction"), ("Id", "track_champ"), ("RequiredPoints", 50), ("ProductItemTypeId", productType), ("RewardType", rewardType),
            ("ExtraParams", extraParams), ("RewardAmount", amount), ("Premium", 0), ("SortOrder", 1));
        database.Tables["LAST_INSERT_ID"] = Table(("Id", NewItemId));
        database.Tables["FROM users_reward_tracks "] = Table(("TrackId", "introduction"), ("Points", 60), ("Premium", 0));

        return database;
    }

    private static DataTable Rows(string[] columns, params object[][] rows)
    {
        var table = new DataTable();

        for (var i = 0; i < columns.Length; i++) {
            table.Columns.Add(columns[i], rows[0][i].GetType());
        }

        foreach (var row in rows) {
            table.Rows.Add(row);
        }

        return table;
    }

    private static DataTable Table(params (string Column, object Value)[] row)
    {
        var table = new DataTable();

        foreach (var (column, value) in row) {
            table.Columns.Add(column, value is DBNull ? typeof(DateTimeOffset) : value.GetType());
        }

        table.Rows.Add(row.Select(cell => cell.Value).ToArray());

        return table;
    }

    private sealed class FurniDefinitions(params ItemDefinition[] definitions) : IItemDataManager
    {
        public Dictionary<uint, ItemDefinition> Items { get; } = definitions.ToDictionary(definition => definition.Id);
        public Dictionary<int, uint> Gifts { get; } = new();
        public void Init() { }
        public ItemDefinition? GetItemByName(string name) => Items.Values.FirstOrDefault(definition => definition.ItemName == name);
    }

    /// <summary>Writes the grant on the claim's own transaction, as the real service does.</summary>
    private sealed class HabbiconGrants : IHabbiconService
    {
        public bool Reject { get; init; }
        public List<int> Granted { get; } = new();

        public HabbiconChange Grant(IDbConnection connection, IDbTransaction transaction, int userId, int id)
        {
            if (Reject) {
                throw new HabbiconRejected(HabbiconActionError.InvalidRequest);
            }

            connection.Execute("INSERT INTO users_habbicons (user_id, habbicon_id, state, unseen) VALUES (@userId, @id, 2, TRUE)", new { userId, id }, transaction);
            Granted.Add(id);
            var item = new HabbiconItem(id, "trackicon", 1, HabbiconState.Owned, 0, 0, 0);

            return new(new HabbiconSnapshot([], new Dictionary<int, HabbiconItem> { [id] = item }, [], [id]), [item], null);
        }

        public HabbiconSnapshot Load(int userId) => throw new NotSupportedException();
        public HabbiconChange Change(Habbo habbo, HabbiconAction action, int id) => throw new NotSupportedException();
        public HabbiconChange BuyCatalog(Habbo habbo, int id, int credits, int points, int pointsType) => throw new NotSupportedException();
        public bool Use(int userId, int id) => throw new NotSupportedException();
        public void ClearUnseen(int userId, IReadOnlyList<int> ids) => throw new NotSupportedException();
    }

    private sealed class BadgeDefinitions : IBadgeManager
    {
        private readonly Dictionary<string, BadgeDefinition> _badges = new();

        public BadgeDefinitions(params string[] codes)
        {
            foreach (var code in codes) {
                Add(code);
            }
        }

        public BadgeDefinitions((string Code, string Right) badge) =>
            _badges[badge.Code.ToUpper()] = new() { Code = badge.Code, RequiredRight = badge.Right };

        public IReadOnlyDictionary<string, BadgeDefinition> Badges => _badges;
        public void Add(string code) => _badges[code.ToUpper()] = new() { Code = code };
        public Task Init() => Task.CompletedTask;
        public Task GiveBadge(Habbo habbo, string code) => throw new InvalidOperationException("Claims grant badges in their own transaction.");
        public string? StoreBadge(IDbConnection connection, IDbTransaction transaction, Habbo habbo, string code) => throw new NotSupportedException();
        public void PublishBadge(Habbo habbo, string code) => throw new NotSupportedException();
        public Task RemoveBadge(Habbo habbo, string badge) => throw new NotSupportedException();
        public BadgeReplacement? PrepareReplacement(Habbo habbo, string? previous, string code) => throw new NotSupportedException();
        public Task<List<Badge>> LoadBadgesForHabbo(int userId) => throw new NotSupportedException();
    }

    /// <summary>Serves canned SELECT results and records each committed transaction's statements.</summary>
    private sealed class CountingClock(DateTimeOffset now) : TimeProvider
    {
        public int Reads { get; set; }
        public override DateTimeOffset GetUtcNow()
        {
            Reads++;

            return now;
        }
    }

    private sealed class FakeDatabase : IDatabase
    {
        public Dictionary<string, DataTable> Tables { get; } = new()
        {
            ["FROM users_reward_tracks "] = Table(("TrackId", ""), ("Points", 0), ("Premium", 0)).Clone(),
            ["FROM users_reward_track_tasks "] = Table(("TrackId", ""), ("TaskId", ""), ("ProgressCount", 0)).Clone(),
            ["FROM users_reward_track_prizes "] = Table(("TrackId", ""), ("PrizeId", "")).Clone()
        };
        public List<List<string>> Committed { get; } = new();
        public int RolledBack { get; set; }
        public string? FailOn { get; set; }
        public bool IsConnected() => true;
        public IDbConnection Connection() => new FakeConnection(this);

        public DataTable Select(string sql) => Tables.FirstOrDefault(entry => sql.Contains(entry.Key)).Value?.Copy() ?? new DataTable();
    }

    private sealed class FakeConnection(FakeDatabase database) : DbConnection
    {
        private ConnectionState _state = ConnectionState.Closed;
        public FakeDatabase Store => database;
        [AllowNull] public override string ConnectionString { get; set; } = "";
        public override string Database => "";
        public override string DataSource => "";
        public override string ServerVersion => "";
        public override ConnectionState State => _state;
        public override void ChangeDatabase(string databaseName) { }
        public override void Close() => _state = ConnectionState.Closed;
        public override void Open() => _state = ConnectionState.Open;
        protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) => new FakeTransaction(this);
        protected override DbCommand CreateDbCommand() => new FakeCommand { Connection = this };
    }

    private sealed class FakeTransaction(FakeConnection connection) : DbTransaction
    {
        private bool _done;
        public List<string> Statements { get; } = new();
        public override IsolationLevel IsolationLevel => IsolationLevel.RepeatableRead;
        protected override DbConnection DbConnection => connection;

        public override void Commit()
        {
            connection.Store.Committed.Add(Statements);
            _done = true;
        }

        public override void Rollback()
        {
            if (_done) {
                return;
            }

            connection.Store.RolledBack++;
            _done = true;
        }

        protected override void Dispose(bool disposing)
        {
            Rollback();
            base.Dispose(disposing);
        }
    }

    private sealed class FakeCommand : DbCommand
    {
        [AllowNull] public override string CommandText { get; set; } = "";
        public override int CommandTimeout { get; set; }
        public override CommandType CommandType { get; set; }
        public override bool DesignTimeVisible { get; set; }
        public override UpdateRowSource UpdatedRowSource { get; set; }
        protected override DbConnection? DbConnection { get; set; }
        protected override DbParameterCollection DbParameterCollection { get; } = new FakeParameters();
        protected override DbTransaction? DbTransaction { get; set; }
        private FakeDatabase Owner => ((FakeConnection)DbConnection!).Store;
        public override void Cancel() { }
        public override void Prepare() { }
        public override object? ExecuteScalar() => CommandText.StartsWith("SELECT id FROM users") ? 7 : null;
        protected override DbParameter CreateDbParameter() => new FakeParameter();

        public override int ExecuteNonQuery()
        {
            if (Owner.FailOn != null && CommandText.Contains(Owner.FailOn)) {
                throw new InvalidOperationException("Injected write failure.");
            }

            if (DbTransaction is FakeTransaction transaction) {
                transaction.Statements.Add(CommandText);
            }
            else {
                Owner.Committed.Add(new() { CommandText });
            }

            return 1;
        }

        protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior)
        {
            if (!CommandText.StartsWith("SELECT", StringComparison.OrdinalIgnoreCase)) {
                return Owner.Select(CommandText).CreateDataReader();
            }

            var queries = CommandText.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            return new DataTableReader(queries.Select(Owner.Select).ToArray());
        }
    }

    private sealed class FakeParameter : DbParameter
    {
        public override DbType DbType { get; set; }
        public override ParameterDirection Direction { get; set; }
        public override bool IsNullable { get; set; }
        [AllowNull] public override string ParameterName { get; set; } = "";
        public override int Size { get; set; }
        [AllowNull] public override string SourceColumn { get; set; } = "";
        public override bool SourceColumnNullMapping { get; set; }
        public override object? Value { get; set; }
        public override void ResetDbType() { }
    }

    private sealed class FakeParameters : DbParameterCollection
    {
        private readonly List<DbParameter> _items = [];
        public override int Count => _items.Count;
        public override object SyncRoot => _items;
        public override int Add(object value)
        {
            _items.Add((DbParameter)value);

            return _items.Count - 1;
        }
        public override void AddRange(Array values)
        {
            foreach (var value in values) {
                Add(value);
            }
        }
        public override void Clear() => _items.Clear();
        public override bool Contains(object value) => _items.Contains((DbParameter)value);
        public override bool Contains(string value) => IndexOf(value) >= 0;
        public override void CopyTo(Array array, int index) => ((System.Collections.ICollection)_items).CopyTo(array, index);
        public override System.Collections.IEnumerator GetEnumerator() => _items.GetEnumerator();
        public override int IndexOf(object value) => _items.IndexOf((DbParameter)value);
        public override int IndexOf(string parameterName) => _items.FindIndex(p => p.ParameterName == parameterName);
        public override void Insert(int index, object value) => _items.Insert(index, (DbParameter)value);
        public override void Remove(object value) => _items.Remove((DbParameter)value);
        public override void RemoveAt(int index) => _items.RemoveAt(index);
        public override void RemoveAt(string parameterName) => RemoveAt(IndexOf(parameterName));
        protected override DbParameter GetParameter(int index) => _items[index];
        protected override DbParameter GetParameter(string parameterName) => _items[IndexOf(parameterName)];
        protected override void SetParameter(int index, DbParameter value) => _items[index] = value;
        protected override void SetParameter(string parameterName, DbParameter value) => _items[IndexOf(parameterName)] = value;
    }

    private sealed class BodyReader(byte[] body)
    {
        private int _at;

        public bool Bool() => body[_at++] != 0;

        public int Int()
        {
            var value = BinaryPrimitives.ReadInt32BigEndian(body.AsSpan(_at));
            _at += 4;

            return value;
        }

        public string String()
        {
            var length = BinaryPrimitives.ReadUInt16BigEndian(body.AsSpan(_at));
            var value = Encoding.UTF8.GetString(body, _at + 2, length);
            _at += 2 + length;

            return value;
        }

        public void Skip(int bytes) => _at += bytes;
    }

    /// <summary>A Flash client on a real revision profile; records outgoing headers and bodies.</summary>
    private sealed class TestClient : GameClient
    {
        private readonly List<byte[]> _bodies = new();
        public List<uint> Sent { get; } = new();

        public TestClient(Revision revision) : base(TestGameServer.Instance, new FlashPacketFactory(), TestLogging.GameClient)
        {
            Revision = revision;
            SendCallback = args =>
            {
                _bodies.Add(args.MemoryBuffer.Slice(6).ToArray());

                return false;
            };
        }

        /// <summary>Result code of the last RewardTrackClaimResult: string track, string prize, int result.</summary>
        public RewardTrackResults ClaimResult()
        {
            var body = _bodies[Sent.LastIndexOf(ServerPacketHeader.RewardTrackClaimResultComposer)];

            return (RewardTrackResults)BinaryPrimitives.ReadInt32BigEndian(body.AsSpan(body.Length - 4));
        }

        /// <summary>Result code of the last RewardTrackPremiumPurchaseResult: string track, int result, int points.</summary>
        public RewardTrackResults PremiumResult()
        {
            var body = _bodies[Sent.LastIndexOf(ServerPacketHeader.RewardTrackPremiumPurchaseResultComposer)];

            return (RewardTrackResults)BinaryPrimitives.ReadInt32BigEndian(body.AsSpan(body.Length - 8));
        }

        public bool FailSends { get; set; }

        public void ClearBodies() => _bodies.Clear();

        /// <summary>Every RewardTracks packet sent: bool disabled, int count, tracks, bool reload.</summary>
        public List<(bool Reload, List<(string Id, int Points, List<string> Tasks)> Tracks)> TrackLists()
        {
            var lists = new List<(bool, List<(string, int, List<string>)>)>();

            for (var i = 0; i < Sent.Count; i++) {
                if (Sent[i] != ServerPacketHeader.RewardTracksComposer) {
                    continue;
                }

                var reader = new BodyReader(_bodies[i]);
                reader.Bool();
                var tracks = new List<(string, int, List<string>)>();

                for (var count = reader.Int(); count > 0; count--) {
                    var id = reader.String();
                    reader.String();
                    var points = reader.Int();

                    if (reader.Bool()) {
                        reader.Skip(8 + 4 * 3);
                    }

                    reader.Skip(3);
                    var tasks = new List<string>();

                    for (var task = reader.Int(); task > 0; task--) {
                        tasks.Add(reader.String());
                        reader.String();
                        reader.String();
                        reader.Skip(5);
                        reader.Skip(reader.Int() * 9);
                    }

                    for (var prize = reader.Int(); prize > 0; prize--) {
                        reader.String();
                        reader.Skip(6);
                        reader.String();
                        reader.String();
                        reader.Skip(7);
                    }

                    tracks.Add((id, points, tasks));
                }

                lists.Add((reader.Bool(), tracks));
            }

            return lists;
        }

        internal override (bool Complete, bool Malformed, uint MessageId, int HeaderLength, int Length) GetMessageIdAndPacketLength(ReadOnlyMemory<byte> buffer) =>
            (true, false, 0, 0, 0);

        public override void CreateHeader(Memory<byte> memory, uint messageId)
        {
            if (FailSends) {
                throw new IOException("The connection is gone.");
            }

            Sent.Add(messageId);
        }
    }
}
