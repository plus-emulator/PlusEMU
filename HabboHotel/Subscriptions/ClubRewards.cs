using System.Data;
using System.Globalization;
using Plus.Core.Settings;
using Plus.Database;
using Plus.HabboHotel.Catalog;
using Plus.HabboHotel.Earnings;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.Authentication;
using Plus.HabboHotel.Users.Inventory.Furniture;
using Plus.Communication.Packets.Outgoing.Earnings;

namespace Plus.HabboHotel.Subscriptions;

public class ClubRewards(IDatabase database, ICatalogManager catalog, IGameClientManager clients,
    ISettingsManager settings, IAccountSessionGate sessionGate, TimeProvider clock, Plus.HabboHotel.Permissions.IAccessControl permissions) : IClubRewards
{
    // Paydays and month windows follow the UTC calendar, whatever offset the captured instant carries.
    internal static DateTimeOffset NextPayday(DateTimeOffset now)
    {
        var utc = now.ToUniversalTime();

        return new DateTimeOffset(utc.Year, utc.Month, 1, 0, 0, 0, TimeSpan.Zero).AddMonths(1);
    }
    internal static int StreakBonus(int days) => days >= 365 ? 30 : days >= 180 ? 25 : days >= 90 ? 20 : days >= 60 ? 15 : days >= 30 ? 10 : days >= 7 ? 5 : 0;
    internal static int SpendingBonus(long spent, double percentage) => (int)Math.Clamp(Math.Floor(spent * percentage), 0, int.MaxValue);
    // Polaris excludes redeemable credit furniture from its shop-spending query.
    internal static bool EligibleCatalogPurchase(string name) => !name.StartsWith("CF_", StringComparison.OrdinalIgnoreCase) && !name.StartsWith("CFC_", StringComparison.OrdinalIgnoreCase);
    private double Percentage => int.TryParse(settings.GetOptionalValue("club.payday.percentage"), out var percent) ? Math.Clamp(percent, 0, 100) / 100.0 : 0.1;

    // A gift is one plain piece of furniture, given for free.
    private IReadOnlyList<ClubGift> GiftOffers(Habbo habbo)
    {
        using var connection = database.Connection();
        var requirements = ClubRewardStore.GiftRequirements(connection);

        return catalog.Pages.Where(page => page.CanOpen(habbo)).SelectMany(page => page.Offers.Values).DistinctBy(offer => offer.Id)
            .Where(offer => requirements.ContainsKey(offer.Id) && offer.Enabled && offer.CanPurchase(habbo) && !offer.IsLimited &&
                offer.Products is [{ Type: CatalogProductType.Furni, Amount: > 0 and <= 100, Definition.InteractionType: InteractionType.None }])
            .Select(offer => new ClubGift(offer, requirements[offer.Id])).ToArray();
    }

    public ClubGiftInfo Gifts(Habbo habbo)
    {
        var now = clock.GetUtcNow();
        var membership = habbo.Access.Membership;
        var elapsed = membership.Elapsed(now);
        var next = (int)((ClubMembership.Period - elapsed % ClubMembership.Period + ClubMembership.Day - 1) / ClubMembership.Day);

        return new(membership.Active(now) ? next : 0, membership.Active(now) ? membership.AvailableGifts(now) : 0, elapsed / ClubMembership.Day, GiftOffers(habbo));
    }

    public ClubGiftClaim? Claim(Habbo habbo, string productCode)
    {
        lock (habbo.WalletSync) {
            return habbo.WalletClosed ? null : ClaimLocked(habbo, productCode);
        }
    }
    private ClubGiftClaim? ClaimLocked(Habbo habbo, string productCode)
    {
        // The gift furniture is handed into the loaded inventory, so nothing is claimed without one.
        if (productCode.Length is 0 or > 100 || ClubAccess.LevelFor(habbo.Access) == 0 || habbo.Inventory is not { } inventory) {
            return null;
        }

        var gift = GiftOffers(habbo).FirstOrDefault(gift => gift.Offer.LocalizationKey == productCode);

        if (gift == null) {
            return null;
        }

        var received = new List<InventoryItem>();
        using var connection = database.Connection();
        connection.Open();
        using var transaction = connection.BeginTransaction();
        var membership = ClubRewardStore.LockMembership(connection, transaction, habbo.Id);
        var now = clock.GetUtcNow();

        if (membership == null || !membership.Active(now) ||
            membership.AvailableGifts(now) < 1 || membership.Elapsed(now) / ClubMembership.Day < gift.DaysRequired) {
            return null;
        }

        // Recheck enabled state under the transaction as well as the catalog snapshot.
        var required = ClubRewardStore.LockGiftOffer(connection, transaction, gift.Offer.Id);

        if (required == null || required < 0 || membership.Elapsed(now) / ClubMembership.Day < required) {
            return null;
        }

        ClubRewardStore.RecordGift(connection, transaction, habbo.Id, membership.GiftsClaimed + 1, gift.Offer.Id, now);

        var definition = gift.Offer.Definition!;

        for (var i = 0; i < gift.Offer.Amount; i++) {
            var id = ClubRewardStore.CreateGiftItem(connection, transaction, habbo.Id, definition.Id);
            received.Add(new InventoryItem { Id = id, OwnerId = (uint)habbo.Id, Definition = definition });
        }

        ClubRewardStore.IncrementGiftsClaimed(connection, transaction, habbo.Id);
        transaction.Commit();
        // Refresh only the membership holder; the caller publishes the gift and updated status.
        permissions.Refresh(habbo.Id);

        foreach (var item in received) {
            inventory.Furniture.AddItem(item);
        }

        return new(gift, received);
    }

    internal static void RecordSpending(IDbConnection connection, IDbTransaction? transaction, int userId, int credits, DateTimeOffset now, bool member)
    {
        if (member && credits > 0) {
            ClubRewardStore.RecordSpending(connection, transaction, userId, credits, now);
        }
    }
    public bool Charge(Habbo habbo, int credits, int points = 0, int pointsType = ActivityPointType.Duckets, Func<IDbConnection, IDbTransaction, bool>? deliver = null, bool kickbackEligible = true)
    {
        if (credits < 0 || points < 0 || !ActivityPointType.IsValid(pointsType)) {
            return false;
        }

        return WalletTransaction.Apply(database, habbo, -credits, -points, pointsType, (connection, transaction) =>
        {
            var now = clock.GetUtcNow();
            RecordSpending(connection, transaction, habbo.Id, credits, now, kickbackEligible && habbo.Access.Membership.Active(now));

            return deliver?.Invoke(connection, transaction) ?? true;
        });
    }

    public ClubKickback Kickback(Habbo habbo)
    {
        var now = clock.GetUtcNow().ToUniversalTime();
        var start = new DateTimeOffset(now.Year, now.Month, 1, 0, 0, 0, TimeSpan.Zero).UtcDateTime;
        var membership = habbo.Access.Membership;
        var streak = membership.Active(now) && membership.StartedAt is { } running ? (int)(ClubMembership.WholeSeconds(now - running) / ClubMembership.Day) : 0;
        using var connection = database.Connection();
        var (spent, rewarded, missed) = ClubRewardStore.KickbackTotals(connection, habbo.Id, start, NextPayday(now).UtcDateTime);

        return new(streak, membership.FirstStartedAt is { } first ? first.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture) : "", Percentage,
            (int)Math.Min(int.MaxValue, missed), (int)Math.Min(int.MaxValue, rewarded), (int)Math.Min(int.MaxValue, spent), StreakBonus(streak), SpendingBonus(spent, Percentage), (int)((NextPayday(now) - now).TotalMinutes));
    }

    public void RunPaydays()
    {
        var now = clock.GetUtcNow();
        using var connection = database.Connection();
        var members = ClubRewardStore.MembershipStarts(connection);

        foreach (var member in members) {
            var due = NextPayday(member.Started);
            var last = ClubRewardStore.LastPayday(connection, member.UserId);

            if (last is { } previous) {
                due = previous.AddMonths(1);
            }

            while (due <= now) {
                Pay(member.UserId, due);
                due = due.AddMonths(1);
            }
        }
    }

    private void Pay(int userId, DateTimeOffset payday)
    {
        using var account = sessionGate.Enter(userId);
        using var connection = database.Connection();
        connection.Open();
        using var transaction = connection.BeginTransaction();
        var due = payday.UtcDateTime;

        if (!ClubRewardStore.LockForPayday(connection, transaction, userId, due)) {
            return;
        }

        var interval = ClubRewardStore.ActiveSince(connection, transaction, userId, due);
        var spent = ClubRewardStore.Spending(connection, transaction, userId, payday.AddMonths(-1).UtcDateTime, due);
        var streak = interval is { } started ? (int)(ClubMembership.WholeSeconds(payday - started) / ClubMembership.Day) : 0;
        var streakBonus = StreakBonus(streak);
        var spendingBonus = SpendingBonus(spent, Percentage);
        var paid = interval.HasValue;
        var reward = paid ? (int)Math.Min(int.MaxValue, (long)streakBonus + spendingBonus) : 0;
        ClubRewardStore.RecordPayday(connection, transaction, userId, due, (int)Math.Min(int.MaxValue, spent), streakBonus, spendingBonus, paid);
        IncomeRewardStore.Add(connection, transaction, userId, IncomeRewardCategory.HabboClub, IncomeRewardType.Credits, reward);
        transaction.Commit();

        if (reward > 0) {
            clients.GetClientByUserId(userId)?.Send(new IncomeRewardNotificationComposer(IncomeRewardCategory.HabboClub));
        }
    }
}
