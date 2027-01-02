using Microsoft.Extensions.Logging;
using Plus.Communication.Packets;
using Plus.Communication.Packets.Outgoing.Inventory.Furni;
using Plus.Communication.Packets.Outgoing.Inventory.Purse;
using Plus.Communication.Packets.Outgoing.Notifications;
using Plus.Communication.Packets.Outgoing.Rooms.Engine;
using Plus.Communication.Packets.Outgoing.Rooms.Furni.RentableSpaces;
using Plus.Communication.Packets.Outgoing.Rooms.Notifications;
using Plus.Core.Settings;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Subscriptions;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.Authentication;
using Plus.HabboHotel.Users.Inventory.Furniture;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Rooms.RentableSpaces;

[Singleton]
public interface IRentableSpaceService
{
    void SendStatus(GameClient session, uint spaceId);

    void Rent(GameClient session, uint spaceId);

    void Cancel(GameClient session, uint spaceId);

    /// <summary>Runs a placement or a move in a rented space while the rent cannot end. False, without a call, when the rent does not run.</summary>
    bool WhileRented(Item space, int renterId, uint itemId, Func<bool> place);

    /// <summary>The furni of a renter was placed outside the rented space, so the end of the rent leaves it there.</summary>
    void Forget(Item item);

    /// <summary>Ends every rent whose time is over.</summary>
    void EndExpired();
}

public sealed class RentableSpaceService(IRentableSpaceStore store, IRoomManager rooms, IGameClientManager clients, IClubRewards wallet,
    IAccountSessionGate accounts, IFurnitureInventoryLoader inventories, ISettingsManager settings, TimeProvider clock,
    ILogger<RentableSpaceService> logger) : IRentableSpaceService
{
    public const string EnabledSetting = "rentable_spaces.enabled";

    // A room that was loading while the time ran out shows its furni first; the clean-up then finds them in the room.
    internal static readonly TimeSpan Grace = TimeSpan.FromSeconds(2);

    public void SendStatus(GameClient session, uint spaceId)
    {
        if (FindSpace(session, spaceId) is { } space) {
            session.Send(new RentableSpaceComposer(Status(session.GetHabbo(), space)));
        }
    }

    public void Rent(GameClient session, uint spaceId)
    {
        if (FindSpace(session, spaceId) is not { } space) {
            session.Send(new RentableSpaceRentFailedComposer(RentableSpaceError.NoPermission));

            return;
        }

        var habbo = session.GetHabbo();
        RentableSpaceRent? rent = null;
        RentableSpaceError error;
        RentableSpaceTerms? terms;

        lock (space) {
            terms = store.Terms(space.Id, space.Definition.Id);
            error = Check(habbo, space, terms);

            if (error == RentableSpaceError.None) {
                (error, rent) = Charge(habbo, space, terms!);
            }

            if (rent != null) {
                space.SpaceRent = rent;
                ShowRenter(space);
            }
        }

        if (rent == null) {
            session.Send(new RentableSpaceRentFailedComposer(error));

            return;
        }

        if (terms is { Cost: > 0, PointsType: null }) {
            session.Send(new CreditBalanceComposer(habbo.Credits));
        }
        else if (terms is { Cost: > 0, PointsType: { } type }) {
            session.Send(new HabboActivityPointNotificationComposer(habbo.Currencies[type], -terms.Cost, type));
        }

        session.Send(new RentableSpaceRentOkComposer(rent.SecondsLeft(clock.GetUtcNow())));
    }

    private (RentableSpaceError Error, RentableSpaceRent? Rent) Charge(Habbo habbo, Item space, RentableSpaceTerms terms)
    {
        var now = clock.GetUtcNow();
        var end = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerSecond)).AddSeconds(terms.PeriodSeconds);
        var error = RentableSpaceError.Failed;

        try {
            return wallet.Charge(habbo, terms.PointsType == null ? terms.Cost : 0, terms.PointsType == null ? 0 : terms.Cost, terms.PointsType ?? ActivityPointType.Duckets,
                (connection, transaction) => (error = store.TryRent(connection, transaction, space.Id, space.RoomId, habbo.Id, end)) == RentableSpaceError.None,
                kickbackEligible: false)
                ? (RentableSpaceError.None, new(habbo.Id, habbo.Username, end))
                : (error == RentableSpaceError.None ? RentableSpaceError.Failed : error, null);
        }
        catch (Exception exception) {
            logger.LogError(exception, "Player {UserId} could not rent space {SpaceId}", habbo.Id, space.Id);

            return (RentableSpaceError.Failed, null);
        }
    }

    public void Cancel(GameClient session, uint spaceId)
    {
        if (FindSpace(session, spaceId) is not { } space) {
            return;
        }

        var habbo = session.GetHabbo();

        if (space.SpaceRent is not { } rent) {
            session.Send(new RentableSpaceRentFailedComposer(RentableSpaceError.NotRented));

            return;
        }

        if (rent.RenterId != habbo.Id && !MayCancel(habbo, space)) {
            session.Send(new RentableSpaceRentFailedComposer(RentableSpaceError.NotRentedByYou));

            return;
        }

        if (!End(new(space.Id, space.RoomId, rent.RenterId, rent.ExpiresAt))) {
            session.Send(new RentableSpaceRentFailedComposer(RentableSpaceError.Failed));

            return;
        }

        SendStatus(session, spaceId);
    }

    public bool WhileRented(Item space, int renterId, uint itemId, Func<bool> place)
    {
        lock (space) {
            if (space.SpaceRent is not { } rent || rent.RenterId != renterId || !store.Track(itemId, space.Id, renterId)) {
                return false;
            }

            return place();
        }
    }

    public void Forget(Item item)
    {
        store.Forget(item.Id);
        item.RentedSpaceId = 0;
    }

    public void EndExpired()
    {
        foreach (var rent in store.Expired(clock.GetUtcNow() - Grace)) {
            try {
                End(rent);
            }
            catch (Exception exception) {
                logger.LogError(exception, "Could not end the rent of space {SpaceId}; the next round tries again", rent.SpaceId);
            }
        }
    }

    private static bool MayCancel(Habbo habbo, Item space) => space.UserId == habbo.Id || habbo.Access.Can(PermissionKeys.ModerationTool);

    private static Item? FindSpace(GameClient session, uint spaceId) =>
        session.GetHabbo()?.CurrentRoom?.GetRoomItemHandler()?.GetItem(spaceId) is { IsTemporary: false, IsBuildersClub: false } item && RentableSpace.Is(item.Definition) ? item : null;

    private RentableSpaceStatus Status(Habbo habbo, Item space)
    {
        var terms = store.Terms(space.Id, space.Definition.Id);

        return space.SpaceRent is { } rent
            ? new(true, RentableSpaceError.AlreadyRented, rent.RenterId, rent.RenterName, rent.SecondsLeft(clock.GetUtcNow()), terms?.Cost ?? 0, terms?.PointsType ?? -1)
            : new(false, Check(habbo, space, terms), -1, "", 0, terms?.Cost ?? 0, terms?.PointsType ?? -1);
    }

    private RentableSpaceError Check(Habbo habbo, Item space, RentableSpaceTerms? terms)
    {
        if (terms is not { Enabled: true } || settings.GetOptionalValue(EnabledSetting)?.Trim() == "0") {
            return RentableSpaceError.Disabled;
        }

        if (space.SpaceRent != null) {
            return RentableSpaceError.AlreadyRented;
        }

        if (store.RentsSpace(habbo.Id)) {
            return RentableSpaceError.OneSpaceEach;
        }

        if (habbo.WalletClosed) {
            return RentableSpaceError.NoPermission;
        }

        if (ClubAccess.LevelFor(habbo.Access) < terms.ClubLevel) {
            return RentableSpaceError.NoHabboClub;
        }

        return terms.PointsType is { } type
            ? habbo.Currencies[type] < terms.Cost ? RentableSpaceError.NotEnoughPoints : RentableSpaceError.None
            : habbo.Credits < terms.Cost ? RentableSpaceError.NotEnoughCredits : RentableSpaceError.None;
    }

    private bool End(RunningRent rent)
    {
        IReadOnlySet<uint>? returned;

        if (rooms.TryGetRoom(rent.RoomId, out var room) && room.GetRoomItemHandler()?.GetItem(rent.SpaceId) is { } space) {
            lock (space) {
                returned = EndInRoom(room, space, rent);
            }
        }
        else {
            returned = store.End(rent);
        }

        if (returned == null) {
            return false;
        }

        Return(rent.RenterId, returned);

        return true;
    }

    private IReadOnlySet<uint>? EndInRoom(Room room, Item space, RunningRent rent)
    {
        var handler = room.GetRoomItemHandler();
        var placed = handler.GetFloor.Where(item => item.RentedSpaceId == space.Id && item.UserId == rent.RenterId).ToArray();

        if (!handler.TryReserveTransfers(placed, out var transfer)) {
            return null;
        }

        if (!handler.BeginTransferSql(transfer!, placed)) {
            handler.CancelUnstartedTransfer(transfer!);

            return null;
        }

        IReadOnlySet<uint>? returned;

        try {
            returned = store.End(rent);
        }
        catch {
            handler.CancelRolledBackTransfer(transfer!, placed);
            throw;
        }

        if (returned == null) {
            handler.CancelRolledBackTransfer(transfer!, placed);

            // The rent went away with the account of the renter.
            if (store.Find(space.Id) == null) {
                space.SpaceRent = null;
                ShowRenter(space);
            }

            return null;
        }

        foreach (var item in placed) {
            if (handler.RemoveFurniture(null, item, transfer)) {
                item.RoomId = 0;
                handler.CompleteTransfer(transfer!, item);
            }
        }

        space.SpaceRent = null;
        ShowRenter(space);

        return returned;
    }

    private static void ShowRenter(Item space)
    {
        space.ExtraData = RentableSpace.Data(space.SpaceRent);
        space.GetRoom()?.SendPacket(new ObjectDataUpdateComposer(space.Id, FurnitureDataSnapshot.Capture(space.ExtraData)));
    }

    // The database already holds the furni in the inventory; a player who is offline finds them at the next login.
    private void Return(int renterId, IReadOnlySet<uint> items)
    {
        if (items.Count == 0) {
            return;
        }

        GameClient? client;

        using (accounts.Enter(renterId)) {
            client = clients.GetClientByUserId(renterId);

            if (client?.GetHabbo() is not { Inventory: { } inventory } renter || renter.Id != renterId) {
                return;
            }

            lock (renter.WalletSync) {
                if (renter.AccessClosed) {
                    return;
                }

                foreach (var item in inventories.Load(renterId).GetAwaiter().GetResult().Where(item => items.Contains(item.Id))) {
                    inventory.Furniture.AddItem(item);
                }
            }
        }

        client.Send(new FurniListUpdateComposer());
    }
}
