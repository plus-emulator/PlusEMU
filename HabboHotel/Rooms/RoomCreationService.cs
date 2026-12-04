using Plus.Communication.Packets.Outgoing.Navigator;
using Plus.Core.Settings;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Navigator;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Quests;
using Plus.HabboHotel.Rooms.Chat.Filter;
using Plus.HabboHotel.Subscriptions;
using Plus.HabboHotel.Users.Authentication;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Rooms;

public readonly record struct RoomCreationRequest(
    string Name,
    string Description,
    string ModelName,
    int Category,
    int MaxVisitors,
    int TradeSettings);

[Singleton]
public interface IRoomCreationService
{
    Task SendCreationAvailability(GameClient session);
    Task Create(GameClient session, RoomCreationRequest request);

    /// <summary>
    /// Creates a room for an owner who may be offline, with the checks of a player's request: the name is filtered, the model and the room limit
    /// follow the owner's access. The owner gets no packets and no progress.
    /// </summary>
    Task<RoomCreationResult> CreateFor(RoomOwner owner, RoomCreationRequest request, RoomDecor? decor = null) =>
        Task.FromResult(new RoomCreationResult(RoomCreationRefusal.Failed, null, 0));
}

public enum RoomCreationRefusal
{
    None,
    Name,
    Model,
    RoomLimit,
    Failed,
}

/// <param name="Limit">The most rooms the owner may have, for <see cref="RoomCreationRefusal.RoomLimit"/>.</param>
public readonly record struct RoomCreationResult(RoomCreationRefusal Refusal, RoomData? Room, int Limit);

/// <summary>The walls and the floor of a new room. A copy takes them from its source.</summary>
public sealed record RoomDecor(string Wallpaper, string Floor, string Landscape, int WallThickness, int FloorThickness);

public sealed class RoomCreationService(
    IRoomDataLoader roomData,
    IRoomManager rooms,
    ISettingsManager settings,
    INavigatorManager navigator,
    IWordFilterManager wordFilter,
    IRewardTrackManager rewards,
    IAccountSessionGate accounts) : IRoomCreationService
{
    public async Task SendCreationAvailability(GameClient session)
    {
        var habbo = session.GetHabbo();
        using var account = await accounts.EnterAsync(habbo.Id);
        var limit = ClubLimits.For(habbo.Access, "rooms", settings);
        session.Send(new CanCreateRoomComposer(
            roomData.GetRoomsDataByOwnerSortByName(habbo.Id).Count >= limit,
            limit));
    }

    private static readonly RoomDecor NoDecor = new("0.0", "0.0", "0.0", 0, 0);

    public async Task<RoomCreationResult> CreateFor(RoomOwner owner, RoomCreationRequest request, RoomDecor? decor = null)
    {
        using var account = await accounts.EnterAsync(owner.Id);
        var walls = decor ?? NoDecor;

        return TryCreate(owner.Id, owner.Access, request, (name, description, category, maxVisitors, tradeSettings, model) => rooms.CreateRoom(
            owner, name, description, category, maxVisitors, tradeSettings, model, walls.Wallpaper, walls.Floor, walls.Landscape, walls.WallThickness, walls.FloorThickness), out _);
    }

    public async Task Create(GameClient session, RoomCreationRequest request)
    {
        var habbo = session.GetHabbo();
        using var account = await accounts.EnterAsync(habbo.Id);
        var result = TryCreate(habbo.Id, habbo.Access, request, (filtered, description, category, maxVisitors, tradeSettings, model) => rooms.CreateRoom(
            session, filtered, description, category, maxVisitors, tradeSettings, model), out var name);

        switch (result.Refusal) {
            case RoomCreationRefusal.Name or RoomCreationRefusal.Model:
                return;
            case RoomCreationRefusal.RoomLimit:
                session.Send(new CanCreateRoomComposer(true, result.Limit));

                return;
        }

        if (result.Room is { } created) {
            session.Send(new FlatCreatedComposer(created.Id, name));
            rewards.Progress(session, RewardTrackActions.CreateRoom);
        }

        habbo.Messenger?.NotifyChangesToFriends();
    }

    /// <summary>The checks of a room request, then the creation. The access of the owner decides the models, the room limit, the category and the visitors.</summary>
    /// <param name="name">The name after the word filter.</param>
    private RoomCreationResult TryCreate(int ownerId, UserAccess access, RoomCreationRequest request, Func<string, string, int, int, int, RoomModel, RoomData?> create, out string name)
    {
        name = wordFilter.CheckMessage(request.Name);
        var description = wordFilter.CheckMessage(request.Description);

        if (name.Length is < 3 or > 25) {
            return new(RoomCreationRefusal.Name, null, 0);
        }

        if (!rooms.TryGetModel(request.ModelName, out var model) || !model.CanCreate(access)) {
            return new(RoomCreationRefusal.Model, null, 0);
        }

        var roomLimit = ClubLimits.For(access, "rooms", settings);

        if (roomData.GetRoomsDataByOwnerSortByName(ownerId).Count >= roomLimit) {
            return new(RoomCreationRefusal.RoomLimit, null, roomLimit);
        }

        navigator.TryGetSearchResultList(request.Category, out var category);
        var categoryId = RoomCategoryChoice.Resolve(
            request.Category, category, access, ownerId, ownerId, false);
        var visitorLimit = ClubLimits.For(access, "visitors", settings);
        var maxVisitors = request.MaxVisitors is < 10 || request.MaxVisitors > visitorLimit
            ? 10
            : request.MaxVisitors;
        var tradeSettings = request.TradeSettings is < 0 or > 2 ? 0 : request.TradeSettings;
        var created = create(name, description, categoryId, maxVisitors, tradeSettings, model);

        return new(created == null ? RoomCreationRefusal.Failed : RoomCreationRefusal.None, created, roomLimit);
    }
}
