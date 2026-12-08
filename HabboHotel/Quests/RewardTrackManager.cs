using System.Data;
using Dapper;
using Microsoft.Extensions.Logging;
using Plus.Communication.Packets;
using Plus.Communication.Packets.Outgoing.Inventory.Badges;
using Plus.Communication.Packets.Outgoing.Inventory.Bots;
using Plus.Communication.Packets.Outgoing.Inventory.Furni;
using Plus.Communication.Packets.Outgoing.Inventory.Purse;
using Plus.Communication.Packets.Outgoing.Notifications;
using Plus.Communication.Packets.Outgoing.Quests;
using Plus.Core;
using Plus.Database;
using Plus.HabboHotel.Badges;
using Plus.HabboHotel.Campaigns;
using Plus.HabboHotel.Catalog;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Habbicons;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Quests.DailyTasks;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.Badges;
using Plus.HabboHotel.Users.Inventory.Bots;
using Plus.HabboHotel.Users.Inventory.Furniture;

namespace Plus.HabboHotel.Quests;

public sealed class RewardTrackManager : IRewardTrackManager, IStartable
{
    public static RewardTrackManager? Current { get; private set; }

    private readonly ILogger<RewardTrackManager> _logger;
    private readonly IDatabase _database;
    private readonly IBadgeManager _badgeManager;
    private readonly TimeProvider _clock;
    private readonly ICampaigns _campaigns;
    private readonly IDailyTaskManager? _dailyTasks;
    private readonly IItemDataManager? _items;
    private readonly IItemFactory? _itemFactory;
    private static readonly CatalogBotPurchaseStore BotStore = new();
    private readonly IHabbiconService? _habbicons;
    private readonly IHabbiconAchievementService? _habbiconAchievements;
    private readonly object _definitions = new();
    private readonly object _gates = new();
    private readonly Dictionary<int, object> _userGates = new();
    private readonly Dictionary<int, Dictionary<string, UserRewardTrackState>> _users = new();
    private readonly HashSet<int> _loaded = new();
    private List<RewardTrack> _tracks = new();

    public RewardTrackManager(ILogger<RewardTrackManager> logger, IDatabase database, IBadgeManager badgeManager, TimeProvider clock, ICampaigns campaigns,
        IDailyTaskManager? dailyTasks = null, IItemDataManager? items = null, IItemFactory? itemFactory = null, IHabbiconService? habbicons = null,
        IHabbiconAchievementService? habbiconAchievements = null)
    {
        _logger = logger;
        _database = database;
        _badgeManager = badgeManager;
        _clock = clock;
        _campaigns = campaigns;
        // Every progress action also reaches the daily tasks, and a claimed daily task is an action of its own.
        _dailyTasks = dailyTasks;
        _items = items;
        _itemFactory = itemFactory;
        _habbicons = habbicons;
        _habbiconAchievements = habbiconAchievements;

        if (dailyTasks != null) {
            dailyTasks.TaskClaimed += session => Progress(session, RewardTrackActions.ClaimDailyTask);
        }

        Current = this;
    }

    public int StartOrder => 30;

    public async Task Start()
    {
        try {
            var tracks = await LoadDefinitions();

            lock (_definitions) {
                _tracks = tracks;
            }

            _logger.LogInformation("Loaded {Count} reward tracks.", tracks.Count);
        }
        catch (Exception exception) {
            lock (_definitions) {
                _tracks = new();
            }

            _logger.LogError(exception, "Reward track definitions failed to load.");
        }
    }

    /// <summary>Swaps in the stored track definitions. Player progress stays as it is.</summary>
    public async Task ReloadDefinitions()
    {
        try {
            var tracks = await LoadDefinitions();

            lock (_definitions) {
                _tracks = tracks;
            }

            _logger.LogInformation("Reloaded {Count} reward tracks.", tracks.Count);
        }
        catch (Exception exception) {
            _logger.LogError(exception, "Reward track definitions failed to reload. The loaded tracks stay.");
        }
    }

    public void Progress(GameClient session, string actionType, int amount = 1) => Progress(session, actionType, amount, null);

    public void Progress(GameClient session, string actionType, int amount, string? parameter)
    {
        if (session == null) {
            return;
        }

        _dailyTasks?.Progress(session, actionType, amount, parameter);

        var habbo = session.GetHabbo();

        if (habbo == null || amount < 1 || string.IsNullOrEmpty(actionType)) {
            return;
        }

        var tracks = Snapshot();

        if (tracks.Count == 0) {
            return;
        }

        var now = _clock.GetUtcNow();

        lock (Gate(habbo.Id)) {
            if (!EnsureUser(habbo.Id)) {
                return;
            }

            foreach (var track in tracks) {
                if (!IsLive(track, now)) {
                    continue;
                }

                var state = StateFor(habbo.Id, track.Id);

                foreach (var task in track.Tasks) {
                    if (!string.Equals(task.ActionType, actionType, StringComparison.Ordinal)) {
                        continue;
                    }

                    var step = RewardTrackRules.Plan(track, state, task, amount);

                    if (!step.Changed) {
                        continue;
                    }

                    if (!SaveProgress(habbo.Id, track.Id, step, state.Premium)) {
                        continue;
                    }

                    state.Apply(step);
                    SendTrackPacket(session, new RewardTrackProgressComposer(track.Id, step.TaskId, step.Count, state.Points));
                    _logger.LogInformation("Reward track progress user {UserId} task {TaskId} count {Count} points {Points}", habbo.Id, step.TaskId, step.Count, step.PointsGranted);
                }
            }
        }
    }

    public void ProgressWiredTask(GameClient session, string trackId, string taskId, int score, bool addToExisting)
    {
        var habbo = session?.GetHabbo();

        if (habbo == null) {
            return;
        }

        var now = _clock.GetUtcNow();
        var track = FindLive(Snapshot(), trackId, now);
        var task = track?.Tasks.FirstOrDefault(task => string.Equals(task.Id, taskId, StringComparison.Ordinal));

        if (track == null || task == null || !string.Equals(task.ActionType, RewardTrackActions.CustomWiredAction, StringComparison.Ordinal)) {
            return;
        }

        lock (Gate(habbo.Id)) {
            if (!EnsureUser(habbo.Id)) {
                return;
            }

            var state = StateFor(habbo.Id, track.Id);
            var step = RewardTrackRules.PlanScore(track, state, task, score, addToExisting);

            if (!step.Changed || !SaveProgress(habbo.Id, track.Id, step, state.Premium)) {
                return;
            }

            state.Apply(step);
            SendTrackPacket(session!, new RewardTrackProgressComposer(track.Id, step.TaskId, step.Count, state.Points));
        }
    }

    public void SendTracks(GameClient session) => SendTracks(session, false);

    /// <summary>Sends the live tracks. <paramref name="reload"/> tells an open track window that the list changed.</summary>
    public void SendTracks(GameClient session, bool reload)
    {
        if (session == null) {
            return;
        }

        var habbo = session.GetHabbo();

        if (habbo == null) {
            return;
        }

        var tracks = Snapshot();
        var now = _clock.GetUtcNow();

        lock (Gate(habbo.Id)) {
            if (tracks.Count > 0 && !EnsureUser(habbo.Id)) {
                return;
            }

            var wire = new List<RewardTrackWireTrack>();

            foreach (var track in tracks) {
                if (!IsLive(track, now)) {
                    continue;
                }

                wire.Add(RewardTrackWireSnapshot.Capture(track, StateFor(habbo.Id, track.Id)));
            }

            SendTrackPacket(session, new RewardTracksComposer(false, System.Collections.Immutable.ImmutableArray.CreateRange(wire), reload));
        }
    }

    public Task Claim(GameClient session, string trackId, string prizeId)
    {
        if (session == null) {
            return Task.CompletedTask;
        }

        var habbo = session.GetHabbo();

        if (habbo == null) {
            return Task.CompletedTask;
        }

        lock (Gate(habbo.Id)) {
            if (!EnsureUser(habbo.Id)) {
                _logger.LogError("Reward track claim load failed for user {UserId}", habbo.Id);

                return Task.CompletedTask;
            }

            var now = _clock.GetUtcNow();
            var track = FindLive(Snapshot(), trackId, now);
            var state = track == null ? null : StateFor(habbo.Id, track.Id);
            var result = RewardTrackRules.PreviewClaim(track, state, prizeId);

            if (result != RewardTrackResults.Ok || track == null || state == null) {
                LogClaim(habbo.Id, trackId, prizeId, result);
                SendTrackPacket(session, new RewardTrackClaimResultComposer(trackId, prizeId, result));

                return Task.CompletedTask;
            }

            var prize = track.GetPrize(prizeId);

            // Every product is looked up before the claim is stored, so a claim is never stored without its reward.
            if (prize == null || RewardTrackRules.Grant(prize) is not { } grant || Resolve(habbo, grant) is not { } resolved) {
                _logger.LogError("Reward track prize {PrizeId} of track {TrackId} has no grantable product", prizeId, trackId);
                LogClaim(habbo.Id, trackId, prizeId, RewardTrackResults.Unknown);
                SendTrackPacket(session, new RewardTrackClaimResultComposer(trackId, prizeId, RewardTrackResults.Unknown));

                return Task.CompletedTask;
            }

            if (StoreClaim(habbo, track, prize.Id, resolved, now) is not { } delivered) {
                // Nothing was committed; the prize stays claimable so the player can retry.
                LogClaim(habbo.Id, trackId, prizeId, RewardTrackResults.Unknown);
                SendTrackPacket(session, new RewardTrackClaimResultComposer(trackId, prizeId, RewardTrackResults.Unknown));

                return Task.CompletedTask;
            }

            state.MarkClaimed(prize.Id);
            Publish(session, habbo, resolved, delivered);
            LogClaim(habbo.Id, trackId, prizeId, RewardTrackResults.Ok);
            SendTrackPacket(session, new RewardTrackClaimResultComposer(trackId, prizeId, RewardTrackResults.Ok));

            if (resolved is RewardTrackCurrencyGrant currency) {
                session.Send(currency.Type == ProductItemType.Credits
                    ? new CreditBalanceComposer(habbo.Credits)
                    : new HabboActivityPointNotificationComposer(habbo.Currencies[currency.Type], currency.Amount, currency.Type));
            }
        }

        return Task.CompletedTask;
    }

    public void PurchasePremium(GameClient session, string trackId)
    {
        if (session == null || string.IsNullOrEmpty(trackId)) {
            return;
        }

        var habbo = session.GetHabbo();

        if (habbo == null) {
            return;
        }

        lock (Gate(habbo.Id)) {
            if (!EnsureUser(habbo.Id)) {
                _logger.LogError("Reward track premium load failed for user {UserId}", habbo.Id);

                return;
            }

            var now = _clock.GetUtcNow();
            var track = FindLive(Snapshot(), trackId, now);
            var state = track == null ? null : StateFor(habbo.Id, track.Id);

            lock (habbo.WalletSync) {
                if (habbo.WalletClosed) {
                    _logger.LogError("Reward track premium skipped because the wallet is closed for user {UserId}", habbo.Id);

                    return;
                }

                var quote = RewardTrackRules.Quote(track, state, habbo.Credits, habbo.Diamonds);

                if (quote.Result != RewardTrackResults.Ok || track == null || state == null) {
                    LogPremium(habbo.Id, trackId, quote.Result);
                    SendTrackPacket(session, new RewardTrackPremiumPurchaseResultComposer(trackId, quote.Result, quote.Points));

                    return;
                }

                var costCredits = Math.Max(0, track.PremiumCostCredits);
                var costDiamonds = Math.Max(0, track.PremiumCostDiamonds);

                var bought = BuyPremium(habbo.Id, track, costCredits, costDiamonds, quote.Points, now);

                if (bought == null) {
                    return;
                }

                if (bought != RewardTrackResults.Ok) {
                    LogPremium(habbo.Id, trackId, bought.Value);
                    SendTrackPacket(session, new RewardTrackPremiumPurchaseResultComposer(trackId, bought.Value, state.Points));

                    return;
                }

                habbo.Credits = quote.Credits;
                habbo.Diamonds = quote.Diamonds;
                state.ApplyPremium(quote.Points);

                if (costCredits > 0) {
                    session.Send(new CreditBalanceComposer(habbo.Credits));
                }

                if (costDiamonds > 0) {
                    session.Send(new HabboActivityPointNotificationComposer(habbo.Diamonds, -costDiamonds, 5));
                }

                LogPremium(habbo.Id, trackId, RewardTrackResults.Ok);
                SendTrackPacket(session, new RewardTrackPremiumPurchaseResultComposer(trackId, RewardTrackResults.Ok, state.Points));
            }
        }
    }

    private bool TryResolveBadge(Habbo habbo, string code, out string badge)
    {
        badge = code;

        if (!_badgeManager.Badges.TryGetValue(code.ToUpper(), out var definition)) {
            return false;
        }

        if (definition.RequiredRight.Length > 0 && !habbo.Access.Can(definition.RequiredRight)) {
            return false;
        }

        badge = definition.Code;

        return true;
    }

    /// <summary>The grant with what it needs looked up: the badge's own code, or the furni definition. Null when it cannot be delivered.</summary>
    private RewardTrackGrant? Resolve(Habbo habbo, RewardTrackGrant grant) => grant switch
    {
        RewardTrackCurrencyGrant => grant,
        RewardTrackBadgeGrant badge when habbo.Inventory != null && TryResolveBadge(habbo, badge.Code, out var code) => new RewardTrackBadgeGrant(code),
        RewardTrackFurniGrant furni when habbo.Inventory != null && _itemFactory != null && FindFurni(furni) is { } definition =>
            new FurniDefinitionGrant(definition, furni.Amount, ""),
        // Habbo gives a pet prize as its pet package furni, which holds the pet's figure until the player opens it.
        RewardTrackPetGrant pet when habbo.Inventory != null && _itemFactory != null && FindPetPackage(pet.PetType) is { } package =>
            new FurniDefinitionGrant(package, pet.Amount, pet.Figure),
        RewardTrackBotGrant bot when habbo.Inventory != null && FindBotPreset(bot) is { } preset => new BotPresetGrant(preset, bot.Amount),
        RewardTrackHabbiconGrant when _habbicons != null => grant,
        _ => null
    };

    // A pet type can have several packages; the newest one is the package the reward tracks give, such as newbie_cat_package.
    private ItemDefinition? FindPetPackage(int petType) =>
        _items?.Items.Values
            .Where(definition => definition.Type == ItemType.Floor && definition.PetPackage is { } package && package.PetType == petType
                                 && package.FurniName is { } furniName && _items.GetItemByName(furniName) != null)
            .OrderByDescending(definition => definition.Revision)
            .ThenBy(definition => definition.Id)
            .FirstOrDefault();

    /// <summary>
    /// The bot preset that names the prize's bot: the preset of its AI type with the same figure, else the first preset of that type.
    /// The bot keeps the prize's figure.
    /// </summary>
    private CatalogBot? FindBotPreset(RewardTrackBotGrant bot)
    {
        try {
            using var connection = _database.Connection();
            var preset = connection.Query<CatalogBot>(
                    "SELECT id AS Id, name AS Name, figure AS Figure, gender AS Gender, motto AS Motto, ai_type AS AiType FROM catalog_bot_presets")
                .Where(preset => string.Equals(preset.AiType, bot.AiType, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(preset => preset.Figure == bot.Figure)
                .ThenBy(preset => preset.Id)
                .FirstOrDefault();

            return preset == null
                ? null
                : new CatalogBot { Id = preset.Id, Name = preset.Name, Gender = preset.Gender, Motto = preset.Motto, AiType = preset.AiType, Figure = bot.Figure };
        }
        catch (Exception exception) {
            _logger.LogError(exception, "Reward track bot presets failed to load");

            return null;
        }
    }

    // Several definitions can share a sprite; the lowest id is the original.
    private ItemDefinition? FindFurni(RewardTrackFurniGrant furni) =>
        _items?.Items.Values
            .Where(definition => definition.SpriteId == furni.SpriteId && definition.Type == furni.Type
                                 && definition.ProductType == (furni.Type == ItemType.Wall ? "i" : "s"))
            .MinBy(definition => definition.Id);

    private Delivered? StoreClaim(Habbo habbo, RewardTrack track, string prizeId, RewardTrackGrant grant, DateTimeOffset claimedAt)
    {
        if (grant is not RewardTrackCurrencyGrant currency) {
            return InsertClaim(habbo, track, prizeId, grant, claimedAt);
        }

        lock (habbo.WalletSync) {
            if (habbo.WalletClosed) {
                _logger.LogError("Reward track claim skipped because the wallet is closed for user {UserId}", habbo.Id);

                return null;
            }

            var balance = currency.Type == ProductItemType.Credits ? habbo.Credits : habbo.Currencies[currency.Type];

            if ((long)balance + currency.Amount > int.MaxValue) {
                return null;
            }

            if (InsertClaim(habbo, track, prizeId, grant, claimedAt) is not { } delivered) {
                return null;
            }

            if (currency.Type == ProductItemType.Credits) {
                habbo.Credits += currency.Amount;
            }
            else {
                habbo.Currencies[currency.Type] += currency.Amount;
            }

            return delivered;
        }
    }

    private Delivered? InsertClaim(Habbo habbo, RewardTrack track, string prizeId, RewardTrackGrant grant, DateTimeOffset claimedAt)
    {
        var userId = habbo.Id;
        var trackId = track.Id;

        try {
            using var connection = _database.Connection();
            connection.Open();
            using var transaction = connection.BeginTransaction();

            // The shared row lock makes a staff disable wait until this claim commits, so a claim never pays after it.
            if (!_campaigns.LockLive(track.CampaignId, claimedAt, connection, transaction)) {
                return null;
            }

            connection.Execute(
                "INSERT INTO users_reward_track_prizes (user_id, track_id, prize_id, claimed_at) VALUES (@userId, @trackId, @prizeId, @claimedAt)",
                new { userId, trackId, prizeId, claimedAt = claimedAt.UtcDateTime }, transaction);
            var delivered = new Delivered([], [], null);

            switch (grant) {
                case RewardTrackCurrencyGrant { Type: ProductItemType.Credits } credits:
                    connection.Execute("UPDATE users SET credits = credits + @amount WHERE id = @userId", new { userId, amount = credits.Amount }, transaction);
                    break;
                case RewardTrackCurrencyGrant points:
                    UserCurrencyStore.Add(connection, userId, points.Type, points.Amount, transaction);
                    break;
                case RewardTrackBadgeGrant badge:
                    // An owned badge keeps its slot.
                    connection.Execute(
                        "INSERT INTO user_badges (user_id, badge_id, badge_slot) VALUES (@userId, @badge, 0) ON DUPLICATE KEY UPDATE badge_slot = badge_slot",
                        new { userId, badge = badge.Code }, transaction);
                    break;
                case FurniDefinitionGrant furni:
                    delivered = delivered with { Items = FurniDelivery.Create(_itemFactory!, connection, transaction, habbo, furni.Definition, furni.ExtraData, furni.Amount, 0, 0) };

                    if (delivered.Items.Count == 0) {
                        return null;
                    }

                    break;
                case BotPresetGrant bots:
                    for (var i = 0; i < bots.Amount; i++) {
                        delivered.Bots.Add(BotStore.Create(connection, transaction, bots.Preset, userId));
                    }

                    break;
                case RewardTrackHabbiconGrant habbicon:
                    delivered = delivered with { Habbicons = _habbicons!.Grant(connection, transaction, userId, habbicon.Id) };
                    break;
            }

            transaction.Commit();

            return delivered;
        }
        catch (Exception exception) {
            _logger.LogError(exception, "Reward track claim write failed for user {UserId} prize {PrizeId}", userId, prizeId);

            return null;
        }
    }

    /// <summary>Puts the committed reward in the loaded inventory and tells the client, with the same packets as a catalog purchase.</summary>
    private void Publish(GameClient session, Habbo habbo, RewardTrackGrant grant, Delivered delivered)
    {
        switch (grant) {
            case RewardTrackBadgeGrant badge when habbo.Inventory is { } inventory && !inventory.Badges.HasBadge(badge.Code):
                inventory.Badges.AddBadge(new Badge(badge.Code, 0));
                session.SendBadgeInventory(habbo.Id, inventory.Badges.Badges.Values);
                session.Send(new FurniListNotificationComposer(1, 4));
                break;
            case FurniDefinitionGrant when habbo.Inventory is { } inventory:
                foreach (var item in delivered.Items) {
                    if (inventory.Furniture.AddItem(item.ToInventoryItem())) {
                        session.Send(new FurniListNotificationComposer(item.Id, 1));
                    }
                }

                session.Send(new FurniListUpdateComposer());
                break;
            case BotPresetGrant when habbo.Inventory is { } inventory:
                foreach (var bot in delivered.Bots) {
                    inventory.Bots.AddBot(bot);
                }

                session.Send(new BotInventoryComposer(BotInventorySnapshot.Capture(inventory.Bots.Bots.Values)));

                foreach (var bot in delivered.Bots) {
                    session.Send(new FurniListNotificationComposer((uint)bot.Id, 5));
                }

                break;
            case RewardTrackHabbiconGrant when delivered.Habbicons is { } change:
                HabbiconMessages.Publish(session, change);
                _habbiconAchievements?.Reconcile(session, change.Snapshot);
                break;
        }
    }

    /// <summary>Ok, NotEnoughCurrency, or Unknown when the campaign is no longer live. Null when the write failed.</summary>
    private RewardTrackResults? BuyPremium(int userId, RewardTrack track, int credits, int diamonds, int points, DateTimeOffset now)
    {
        var trackId = track.Id;

        try {
            using var connection = _database.Connection();
            connection.Open();
            using var transaction = connection.BeginTransaction();

            if (!_campaigns.LockLive(track.CampaignId, now, connection, transaction)) {
                return RewardTrackResults.Unknown;
            }

            var balance = connection.QuerySingleOrDefault<int?>("SELECT credits FROM users WHERE id = @userId FOR UPDATE", new { userId }, transaction);

            if (balance == null || balance < credits ||
                UserCurrencyStore.Get(connection, userId, ActivityPointType.Diamonds, transaction, forUpdate: true) < diamonds) {
                return RewardTrackResults.NotEnoughCurrency;
            }

            connection.Execute("UPDATE users SET credits = credits - @credits WHERE id = @userId", new { userId, credits }, transaction);
            UserCurrencyStore.Add(connection, userId, ActivityPointType.Diamonds, -diamonds, transaction);
            connection.Execute(
                """
                INSERT INTO users_reward_tracks (user_id, track_id, points, premium)
                VALUES (@userId, @trackId, @points, 1)
                ON DUPLICATE KEY UPDATE points = VALUES(points), premium = 1
                """,
                new { userId, trackId, points }, transaction);
            transaction.Commit();

            return RewardTrackResults.Ok;
        }
        catch (Exception exception) {
            _logger.LogError(exception, "Reward track premium write failed for user {UserId} track {TrackId}", userId, trackId);

            return null;
        }
    }

    private bool SaveProgress(int userId, string trackId, RewardTrackStep step, bool premium)
    {
        try {
            using var connection = _database.Connection();
            connection.Open();
            using var transaction = connection.BeginTransaction();
            connection.Execute(
                """
                INSERT INTO users_reward_track_tasks (user_id, track_id, task_id, progress_count)
                VALUES (@userId, @trackId, @taskId, @count)
                ON DUPLICATE KEY UPDATE progress_count = VALUES(progress_count)
                """,
                new { userId, trackId, taskId = step.TaskId, count = step.Count }, transaction);

            if (step.PointsGranted > 0) {
                connection.Execute(
                    """
                    INSERT INTO users_reward_tracks (user_id, track_id, points, premium)
                    VALUES (@userId, @trackId, @points, @premium)
                    ON DUPLICATE KEY UPDATE points = VALUES(points)
                    """,
                    new { userId, trackId, points = step.TotalPoints, premium }, transaction);
            }

            transaction.Commit();

            return true;
        }
        catch (Exception exception) {
            _logger.LogError(exception, "Reward track progress write failed for user {UserId} task {TaskId}", userId, step.TaskId);

            return false;
        }
    }

    private bool EnsureUser(int userId)
    {
        if (_loaded.Contains(userId)) {
            return true;
        }

        try {
            using var connection = _database.Connection();
            var points = connection.Query<UserTrackRow>(
                "SELECT track_id AS TrackId, points AS Points, premium <> 0 AS Premium FROM users_reward_tracks WHERE user_id = @userId",
                new { userId });
            var tasks = connection.Query<UserTaskRow>(
                "SELECT track_id AS TrackId, task_id AS TaskId, progress_count AS ProgressCount FROM users_reward_track_tasks WHERE user_id = @userId",
                new { userId });
            var prizes = connection.Query<UserPrizeRow>(
                "SELECT track_id AS TrackId, prize_id AS PrizeId FROM users_reward_track_prizes WHERE user_id = @userId",
                new { userId });
            var states = new Dictionary<string, UserRewardTrackState>(StringComparer.Ordinal);

            foreach (var row in points) {
                states[row.TrackId] = new UserRewardTrackState(row.TrackId, row.Points, row.Premium != 0);
            }

            foreach (var row in tasks) {
                if (!states.TryGetValue(row.TrackId, out var state)) {
                    state = new UserRewardTrackState(row.TrackId, 0, false);
                    states[row.TrackId] = state;
                }

                state.SetStoredCount(row.TaskId, row.ProgressCount);
                state.SetPeak(row.TaskId, row.ProgressCount);
            }

            foreach (var row in prizes) {
                if (!states.TryGetValue(row.TrackId, out var state)) {
                    state = new UserRewardTrackState(row.TrackId, 0, false);
                    states[row.TrackId] = state;
                }

                state.MarkClaimed(row.PrizeId);
            }

            _users[userId] = states;
            _loaded.Add(userId);

            return true;
        }
        catch (Exception exception) {
            _logger.LogError(exception, "Reward track progress load failed for user {UserId}", userId);

            return false;
        }
    }

    private async Task<List<RewardTrack>> LoadDefinitions()
    {
        using var connection = _database.Connection();
        var trackRows = (await connection.QueryAsync<TrackRow>(
            """
            SELECT id AS Id, campaign_id AS CampaignId, theme AS Theme, sort_order AS SortOrder,
                   has_premium <> 0 AS HasPremium, premium_task_points_boost AS Boost,
                   premium_instant_points AS InstantPoints, premium_cost_diamonds AS CostDiamonds,
                   premium_cost_credits AS CostCredits
            FROM reward_tracks
            """)).ToList();
        var taskRows = (await connection.QueryAsync<TaskRow>(
            """
            SELECT track_id AS TrackId, id AS Id, action_type AS ActionType, parameter AS Parameter,
                   premium <> 0 AS Premium, sort_order AS SortOrder
            FROM reward_track_tasks
            """)).ToList();
        var levelRows = (await connection.QueryAsync<LevelRow>(
            """
            SELECT track_id AS TrackId, task_id AS TaskId, level AS Level, required_count AS RequiredCount,
                   points_reward AS PointsReward, premium <> 0 AS Premium
            FROM reward_track_task_levels
            """)).ToList();
        var prizeRows = (await connection.QueryAsync<PrizeRow>(
            """
            SELECT track_id AS TrackId, id AS Id, required_points AS RequiredPoints,
                   product_item_type_id AS ProductItemTypeId, reward_type AS RewardType,
                   extra_params AS ExtraParams, reward_amount AS RewardAmount,
                   premium <> 0 AS Premium, sort_order AS SortOrder
            FROM reward_track_prizes
            """)).ToList();
        var tracks = new Dictionary<string, RewardTrack>(StringComparer.Ordinal);

        foreach (var row in trackRows) {
            tracks[row.Id] = new RewardTrack(row.Id, new CampaignId(row.CampaignId), row.Theme, row.SortOrder, row.HasPremium != 0, row.Boost, row.InstantPoints, row.CostDiamonds, row.CostCredits);
        }

        var levels = levelRows.GroupBy(row => (row.TrackId, row.TaskId)).ToDictionary(
            group => group.Key,
            group => (IReadOnlyList<RewardTrackLevel>)group.OrderBy(row => row.Level).Select(row => new RewardTrackLevel(row.RequiredCount, row.PointsReward, row.Premium != 0)).ToList());

        foreach (var row in taskRows) {
            if (!tracks.TryGetValue(row.TrackId, out var track)) {
                continue;
            }

            levels.TryGetValue((row.TrackId, row.Id), out var taskLevels);
            track.AddTask(new RewardTrackTask(row.Id, row.ActionType, row.Parameter ?? "", row.Premium != 0, row.SortOrder, taskLevels ?? Array.Empty<RewardTrackLevel>()));
        }

        foreach (var row in prizeRows) {
            if (!tracks.TryGetValue(row.TrackId, out var track)) {
                continue;
            }

            track.AddPrize(new RewardTrackPrize(row.Id, row.RequiredPoints, row.ProductItemTypeId, row.RewardType, row.ExtraParams ?? "", row.RewardAmount, row.Premium != 0, row.SortOrder));
        }

        return tracks.Values.OrderBy(track => track.SortOrder).ThenBy(track => track.Id, StringComparer.Ordinal).ToList();
    }

    private List<RewardTrack> Snapshot()
    {
        lock (_definitions) {
            return _tracks;
        }
    }

    private bool IsLive(RewardTrack track, DateTimeOffset now) => _campaigns.Book.IsLive(track.CampaignId, now);

    private RewardTrack? FindLive(List<RewardTrack> tracks, string trackId, DateTimeOffset now)
    {
        foreach (var track in tracks) {
            if (track.Id == trackId && IsLive(track, now)) {
                return track;
            }
        }

        return null;
    }

    private UserRewardTrackState StateFor(int userId, string trackId)
    {
        if (!_users.TryGetValue(userId, out var states)) {
            states = new Dictionary<string, UserRewardTrackState>(StringComparer.Ordinal);
            _users[userId] = states;
        }

        if (!states.TryGetValue(trackId, out var state)) {
            state = new UserRewardTrackState(trackId, 0, false);
            states[trackId] = state;
        }

        return state;
    }

    private object Gate(int userId)
    {
        lock (_gates) {
            if (!_userGates.TryGetValue(userId, out var gate)) {
                gate = new object();
                _userGates[userId] = gate;
            }

            return gate;
        }
    }

    // A session without reward-track headers can't take these packets; sending one would throw
    // inside the login handler and drop the client.
    private static void SendTrackPacket(GameClient session, IServerPacket composer)
    {
        if (session.Revision?.InternalIdToOutgoingIdMapping?.ContainsKey(composer.MessageId) == true) {
            session.Send(composer);
        }
    }

    private void LogClaim(int userId, string trackId, string prizeId, RewardTrackResults result) =>
        _logger.LogInformation("Reward track claim user {UserId} track {TrackId} prize {PrizeId} result {Result}", userId, trackId, prizeId, result);

    private void LogPremium(int userId, string trackId, RewardTrackResults result) =>
        _logger.LogInformation("Reward track premium user {UserId} track {TrackId} result {Result}", userId, trackId, result);

    private sealed class TrackRow
    {
        public string Id { get; set; } = "";
        public int CampaignId { get; set; }
        public string Theme { get; set; } = "";
        public int SortOrder { get; set; }
        public int HasPremium { get; set; }
        public double Boost { get; set; }
        public int InstantPoints { get; set; }
        public int CostDiamonds { get; set; }
        public int CostCredits { get; set; }
    }

    private sealed class TaskRow
    {
        public string TrackId { get; set; } = "";
        public string Id { get; set; } = "";
        public string ActionType { get; set; } = "";
        public string? Parameter { get; set; }
        public int Premium { get; set; }
        public int SortOrder { get; set; }
    }

    private sealed class LevelRow
    {
        public string TrackId { get; set; } = "";
        public string TaskId { get; set; } = "";
        public int Level { get; set; }
        public int RequiredCount { get; set; }
        public int PointsReward { get; set; }
        public int Premium { get; set; }
    }

    private sealed class PrizeRow
    {
        public string TrackId { get; set; } = "";
        public string Id { get; set; } = "";
        public int RequiredPoints { get; set; }
        public int ProductItemTypeId { get; set; }
        public string RewardType { get; set; } = "";
        public string? ExtraParams { get; set; }
        public int RewardAmount { get; set; }
        public int Premium { get; set; }
        public int SortOrder { get; set; }
    }

    private sealed class UserTrackRow
    {
        public string TrackId { get; set; } = "";
        public int Points { get; set; }
        public int Premium { get; set; }
    }

    private sealed class UserTaskRow
    {
        public string TrackId { get; set; } = "";
        public string TaskId { get; set; } = "";
        public int ProgressCount { get; set; }
    }

    private sealed class UserPrizeRow
    {
        public string TrackId { get; set; } = "";
        public string PrizeId { get; set; } = "";
    }

    private sealed record FurniDefinitionGrant(ItemDefinition Definition, int Amount, string ExtraData) : RewardTrackGrant;

    private sealed record BotPresetGrant(CatalogBot Preset, int Amount) : RewardTrackGrant;

    private sealed record Delivered(List<Item> Items, List<Bot> Bots, HabbiconChange? Habbicons);
}
