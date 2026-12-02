using Plus.Communication.Packets.Outgoing.Navigator;
using Plus.Core.Settings;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Navigator;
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

    public Task<RoomCreationResult> CreateFor(RoomOwner owner, RoomCreationRequest request, RoomDecor? decor = null) => throw new NotImplementedException();

    public async Task Create(GameClient session, RoomCreationRequest request)
    {
        var habbo = session.GetHabbo();
        using var account = await accounts.EnterAsync(habbo.Id);
        var name = wordFilter.CheckMessage(request.Name);
        var description = wordFilter.CheckMessage(request.Description);

        if (name.Length is < 3 or > 25 ||
            !rooms.TryGetModel(request.ModelName, out var model) ||
            !model.CanCreate(habbo.Access)) {
            return;
        }

        var roomLimit = ClubLimits.For(habbo.Access, "rooms", settings);

        if (roomData.GetRoomsDataByOwnerSortByName(habbo.Id).Count >= roomLimit) {
            session.Send(new CanCreateRoomComposer(true, roomLimit));

            return;
        }

        navigator.TryGetSearchResultList(request.Category, out var category);
        var categoryId = RoomCategoryChoice.Resolve(
            request.Category, category, habbo.Access, habbo.Id, habbo.Id, false);
        var visitorLimit = ClubLimits.For(habbo.Access, "visitors", settings);
        var maxVisitors = request.MaxVisitors is < 10 || request.MaxVisitors > visitorLimit
            ? 10
            : request.MaxVisitors;
        var tradeSettings = request.TradeSettings is < 0 or > 2 ? 0 : request.TradeSettings;
        var created = rooms.CreateRoom(
            session, name, description, categoryId, maxVisitors, tradeSettings, model);

        if (created != null) {
            session.Send(new FlatCreatedComposer(created.Id, name));
            rewards.Progress(session, RewardTrackActions.CreateRoom);
        }

        habbo.Messenger?.NotifyChangesToFriends();
    }
}
