using Microsoft.Extensions.Logging;
using Plus.Communication.Packets.Outgoing.Navigator;
using Plus.Communication.Packets.Outgoing.Newcomers;
using Plus.Core.Settings;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Navigator;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Users.Authentication;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Users.Newcomers;

[Singleton]
public interface INewcomerService
{
    /// <summary>Whether the hotel leads new players through their first days.</summary>
    bool IsEnabled { get; }

    /// <summary>The screens the client opens before the hotel.</summary>
    IReadOnlyList<LoginAction> LoginActions(Habbo habbo);

    NoobnessLevel LevelOf(Habbo habbo);

    bool IsFirstLoginOfDay(Habbo habbo);

    /// <summary>Ends the name and looks step, after the player took a name.</summary>
    void FinishStyle(Habbo habbo);

    Task SelectRoom(GameClient session, string type);

    /// <summary>The room where new players meet others, or null when nobody is in the hotel.</summary>
    uint? FindLobby();
}

public sealed class NewcomerService(INewcomerStore store, IRoomManager rooms, IRoomDataLoader roomData, IItemDataManager items, ISettingsManager settings,
    IAccountSessionGate accounts, TimeProvider clock, ILogger<NewcomerService> logger) : INewcomerService
{
    private const string FlowSetting = "newcomers.flow_enabled";
    private const string BeginnerHoursSetting = "newcomers.beginner_hours";
    private const string NewHoursSetting = "newcomers.new_hours";
    private const string LobbyRoomSetting = "newcomers.lobby_room";

    public bool IsEnabled => settings.GetOptionalValue(FlowSetting) != "0";

    public IReadOnlyList<LoginAction> LoginActions(Habbo habbo)
    {
        if (!IsEnabled) {
            return [];
        }

        var actions = new List<LoginAction>();

        if (habbo.NewcomerSteps.HasFlag(NewcomerSteps.Style)) {
            actions.Add(LoginAction.ChooseStyle);
        }

        if (CanChooseRoom(habbo)) {
            actions.Add(LoginAction.ChooseRoom);
        }

        return actions;
    }

    public NoobnessLevel LevelOf(Habbo habbo)
    {
        if (!IsEnabled || habbo.AccountCreatedAt is not { } created) {
            return NoobnessLevel.Old;
        }

        var hours = (clock.GetUtcNow() - created).TotalHours;

        return hours < Hours(BeginnerHoursSetting, 24) ? NoobnessLevel.Beginner
            : hours < Hours(NewHoursSetting, 168) ? NoobnessLevel.New
            : NoobnessLevel.Old;
    }

    public bool IsFirstLoginOfDay(Habbo habbo) => habbo.LastOnlineAt is { } last && last.UtcDateTime.Date < clock.GetUtcNow().UtcDateTime.Date;

    public void FinishStyle(Habbo habbo) => Finish(habbo, NewcomerSteps.Style);

    public async Task SelectRoom(GameClient session, string type)
    {
        var habbo = session.GetHabbo();
        using var account = await accounts.EnterAsync(habbo.Id);

        if (!CanChooseRoom(habbo) || store.FindRoom(type) is not { } room || Create(habbo, room) is not { } roomId) {
            session.Send(new SelectInitialRoomComposer(0));

            return;
        }

        habbo.HomeRoom = roomId;
        habbo.NewcomerSteps &= ~NewcomerSteps.Room;
        session.Send(new SelectInitialRoomComposer(roomId));
        session.Send(new FlatCreatedComposer(roomId, Fill(room.RoomName, habbo)));
    }

    public uint? FindLobby() => uint.TryParse(settings.GetOptionalValue(LobbyRoomSetting), out var room) && room > 0 ? room : rooms.TryGetRandomLoadedRoom()?.Id;

    private uint? Create(Habbo habbo, NewcomerRoom room)
    {
        if (!rooms.TryGetModel(room.ModelName, out var model)) {
            return null;
        }

        var owner = new RoomOwner(habbo.Id, habbo.Username, habbo.AccountLevel, habbo.Access);
        var created = rooms.CreateRoom(owner, Fill(room.RoomName, habbo), Fill(room.Description, habbo), RoomCategoryChoice.Fallback, room.UsersMax, 0, model,
            room.Wallpaper, room.Floor, room.Landscape);

        if (created == null) {
            return null;
        }

        try {
            store.MoveIn(habbo.Id, created.Id, room, [.. room.Items.Select(place => (Definition: items.GetItemByName(place.ItemName), Place: place))
                .Where(item => item.Definition != null).Select(item => (item.Definition!, item.Place))]);

            return created.Id;
        }
        catch (Exception exception) {
            logger.LogError(exception, "Could not furnish the first room of user {UserId}", habbo.Id);
            store.Discard(created.Id);

            return null;
        }
    }

    private bool CanChooseRoom(Habbo habbo) =>
        IsEnabled && habbo.NewcomerSteps.HasFlag(NewcomerSteps.Room) && habbo.HomeRoom == 0 && roomData.GetRoomsDataByOwnerSortByName(habbo.Id).Count == 0;

    private void Finish(Habbo habbo, NewcomerSteps step)
    {
        store.Finish(habbo.Id, step);
        habbo.NewcomerSteps &= ~step;
    }

    private int Hours(string key, int standard) => int.TryParse(settings.GetOptionalValue(key), out var hours) ? hours : standard;

    private static string Fill(string text, Habbo habbo) => text.Replace("%username%", habbo.Username);
}
