using System.Globalization;
using Plus.Communication.Packets.Outgoing.Inventory.Purse;
using Plus.Communication.Packets.Outgoing.Notifications;
using Plus.Communication.Packets.Outgoing.Rooms.Engine;
using Plus.HabboHotel.Catalog.Marketplace;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Users.Authentication;
using Plus.HabboHotel.Users.Grants;

namespace Plus.HabboHotel.Users;

/// <summary>A balance of a user: credits, or an activity point type such as duckets, diamonds or a seasonal currency.</summary>
public readonly record struct UserCurrency
{
    private const int CreditsType = -1;

    public static readonly UserCurrency Credits = new(CreditsType);
    public static readonly UserCurrency Duckets = new(ActivityPointType.Duckets);
    public static readonly UserCurrency Diamonds = new(ActivityPointType.Diamonds);
    public static readonly UserCurrency Gotw = new(ActivityPointType.Gotw);

    private UserCurrency(int type) => Type = type;

    /// <summary>The currency number of the client: -1 for credits, otherwise the activity point type.</summary>
    public int Type { get; }

    public bool IsCredits => Type == CreditsType;

    /// <summary>The currency with this client number, or null when the hotel has no such currency.</summary>
    public static UserCurrency? From(int type) => type == CreditsType || ActivityPointType.IsValid(type) ? new UserCurrency(type) : null;
}

/// <summary>
/// Staff currency and motto maintenance: every balance change is persisted before memory or the client sees it. Currency
/// changes to offline accounts are a locked read-modify-write under the session gate, so a concurrent login loads the result.
/// </summary>
public interface IUserMaintenanceService
{
    Task<GrantOutcome> GiveCurrency(Habbo target, UserCurrency currency, int amount);
    Task<GrantOutcome> GiveCurrency(int userId, string currency, int amount);
    Task<GrantOutcome> TakeCurrency(int userId, string currency, int amount);

    /// <summary>Gives any currency of the hotel by its client number: -1 for credits, otherwise an activity point type.</summary>
    Task<GrantOutcome> GiveCurrency(int userId, int type, int amount, PluginGrantKey? key = null);

    /// <summary>Takes any currency of the hotel by its client number: -1 for credits, otherwise an activity point type.</summary>
    Task<GrantOutcome> TakeCurrency(int userId, int type, int amount, PluginGrantKey? key = null);
    Task<bool> SyncCurrency(int userId, string currency);
    Task<bool> ReloadCurrency(int userId, string currency);
    Task<bool> ReloadMotto(int userId);
}

public sealed class UserMaintenanceService(IUserMaintenanceStore store, IAccountSessionGate sessionGate, IGameClientManager clients) : IUserMaintenanceService
{
    public Task<GrantOutcome> GiveCurrency(Habbo target, UserCurrency currency, int amount) =>
        ChangeCurrency(target.Id, currency, currency.Type.ToString(CultureInfo.InvariantCulture), amount, 1, target);

    public Task<GrantOutcome> GiveCurrency(int userId, string currency, int amount) => ChangeCurrency(userId, Alias(currency), currency, amount, 1);

    public Task<GrantOutcome> TakeCurrency(int userId, string currency, int amount) => ChangeCurrency(userId, Alias(currency), currency, amount, -1);

    public Task<GrantOutcome> GiveCurrency(int userId, int type, int amount, PluginGrantKey? key = null) => ChangeCurrency(userId, UserCurrency.From(type), type.ToString(CultureInfo.InvariantCulture), amount, 1, key: key);

    public Task<GrantOutcome> TakeCurrency(int userId, int type, int amount, PluginGrantKey? key = null) => ChangeCurrency(userId, UserCurrency.From(type), type.ToString(CultureInfo.InvariantCulture), amount, -1, key: key);

    public async Task<bool> SyncCurrency(int userId, string currency)
    {
        if (!TryCurrency(currency, out var type)) {
            return false;
        }

        using var held = await sessionGate.EnterAsync(userId);
        var client = clients.GetClientByUserId(userId);
        var habbo = client?.GetHabbo();

        if (client == null || habbo == null) {
            return false;
        }

        lock (habbo.WalletSync) {
            if (habbo.WalletClosed) {
                return false;
            }

            return store.TryWriteCurrency(userId, type, Balance(habbo, type));
        }
    }

    public async Task<bool> ReloadCurrency(int userId, string currency)
    {
        if (!TryCurrency(currency, out var type)) {
            return false;
        }

        using var held = await sessionGate.EnterAsync(userId);
        var client = clients.GetClientByUserId(userId);
        var habbo = client?.GetHabbo();

        if (client == null || habbo == null) {
            return false;
        }

        lock (habbo.WalletSync) {
            if (habbo.WalletClosed) {
                return false;
            }

            if (store.ReadCurrency(userId, type) is not { } value) {
                return false;
            }

            SetBalance(habbo, type, value);
            Publish(client, habbo, type, value);

            return true;
        }
    }

    public async Task<bool> ReloadMotto(int userId)
    {
        using var held = await sessionGate.EnterAsync(userId);
        var client = clients.GetClientByUserId(userId);
        var habbo = client?.GetHabbo();

        if (client == null || habbo == null) {
            return false;
        }

        if (store.ReadMotto(userId) is not { } motto) {
            return false;
        }

        habbo.Motto = motto;
        habbo.ProfileChanged();

        // Outside a room there is nothing to publish; the stored motto is already the current one.
        if (!habbo.InRoom) {
            return true;
        }

        var room = habbo.CurrentRoom;
        var user = room?.GetRoomUserManager().GetRoomUserByHabbo(habbo.Id);

        if (room == null || user == null) {
            return false;
        }

        room.SendPacket(new UserChangeComposer(AvatarChangeSnapshot.Capture(user, false)));

        return true;
    }

    private async Task<GrantOutcome> ChangeCurrency(int userId, UserCurrency? known, string currency, int amount, int sign, Habbo? target = null, PluginGrantKey? key = null)
    {
        if (known is not { } type) {
            return GrantOutcome.Fail(GrantOutcome.InvalidPayload, "Unknown currency.");
        }

        var delta = (long)sign * amount;
        using var held = await sessionGate.EnterAsync(userId);
        var client = clients.GetClientByUserId(userId);
        var habbo = client?.GetHabbo();

        if (client != null && habbo != null && (target == null || ReferenceEquals(target, habbo))) {
            lock (habbo.WalletSync) {
                // A closed wallet has been saved for the last time; the account is written offline below.
                if (!habbo.WalletClosed) {
                    var next = Balance(habbo, type) + delta;

                    if (GrantOutcome.CheckBalance(next) is { } error) {
                        return GrantOutcome.Fail(error);
                    }

                    if (!MarketplaceCommit.Guard(habbo, () => store.TryWriteCurrency(userId, type, (int)next, key))) {
                        return GrantOutcome.Fail(GrantOutcome.UserNotFound);
                    }

                    SetBalance(habbo, type, (int)next);
                    Publish(client, habbo, type, amount, target != null);

                    return GrantOutcome.Success(new { userId, currency, balance = (int)next, online = true });
                }
            }
        }

        if (target != null) {
            return GrantOutcome.Fail(GrantOutcome.UserNotFound);
        }

        var (failure, balance) = store.ChangeCurrency(userId, type, delta, key);

        return failure != null ? GrantOutcome.Fail(failure) : GrantOutcome.Success(new { userId, currency, balance, online = false });
    }

    private static UserCurrency? Alias(string? alias) => TryCurrency(alias, out var currency) ? currency : null;

    // Aliases are the RCON contract: coins and credits are one balance, pixels and duckets are one balance.
    private static bool TryCurrency(string? alias, out UserCurrency currency)
    {
        switch (alias) {
            case "coins" or "credits":
                currency = UserCurrency.Credits;

                return true;
            case "pixels" or "duckets":
                currency = UserCurrency.Duckets;

                return true;
            case "diamonds":
                currency = UserCurrency.Diamonds;

                return true;
            case "gotw":
                currency = UserCurrency.Gotw;

                return true;
            default:
                currency = default;

                return false;
        }
    }

    private static int Balance(Habbo habbo, UserCurrency currency) => currency.IsCredits ? habbo.Credits : habbo.Currencies[currency.Type];

    private static void SetBalance(Habbo habbo, UserCurrency currency, int value)
    {
        if (currency.IsCredits) {
            habbo.Credits = value;
        }
        else {
            habbo.Currencies[currency.Type] = value;
        }
    }

    // The duckets notification carries the signed change for give and take, and the loaded value for reload; take keeps its legacy positive amount.
    private static void Publish(GameClient client, Habbo habbo, UserCurrency currency, int amount, bool notify = false)
    {
        if (currency.IsCredits) {
            client.Send(new CreditBalanceComposer(habbo.Credits));
        }
        else {
            client.Send(new HabboActivityPointNotificationComposer(habbo.Currencies[currency.Type], notify || currency == UserCurrency.Duckets ? amount : 0, currency.Type));
        }
    }
}
