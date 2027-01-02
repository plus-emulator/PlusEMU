using Dapper;
using Plus.Communication.Packets.Incoming.Rooms.Settings;
using Plus.Communication.Packets.Outgoing;
using Plus.HabboHotel.Navigator;
using Plus.HabboHotel.Rooms;
using Xunit;

namespace Plus.Tests;

public partial class PlacedFurniRoomTests
{
    [Theory]
    [InlineData(0, 7, "1", true)]
    [InlineData(28, 7, "1", true)]
    [InlineData(99, 7, "1", true)]
    [InlineData(29, 7, "1", false)]
    [InlineData(0, 8, "1", false)]
    [InlineData(0, 7, "0", false)]
    public void OnlyTheOwnerOfARoomWithoutACategoryIsAsked(int category, int ownerId, string setting, bool asks)
    {
        _room.Category = category;
        _room.OwnerId = ownerId;
        CategoryService(new(), setting).AskOwner(_room, _client);
        Assert.Equal(asks ? [ServerPacketHeader.EnforceRoomCategoryComposer] : [], _client.Sent);
    }

    [Theory]
    [InlineData(29, 1, 29, 1)]
    [InlineData(28, 2, 36, 2)]
    [InlineData(29, 7, 29, 0)]
    public async Task TheChosenCategoryAndTradeModeAreSaved(int category, int trade, int savedCategory, int savedTrade)
    {
        AdmitOwner();
        _client.Sent.Clear();
        List<(uint, int, int, int)> saved = [];
        var rooms = Proxy<IRoomManager>((_, args) => (args[1] = _room) != null);
        await new SaveEnforcedCategorySettingsEvent(rooms, CategoryService(saved, "1")).Parse(_client, ClientPacket((int)RoomId, category, trade));
        Assert.Equal([(RoomId, 7, savedCategory, savedTrade)], saved);
        Assert.Equal((savedCategory, savedTrade), (_room.Category, _room.TradeSettings));
        Assert.Equal([ServerPacketHeader.RoomSettingsSavedComposer, ServerPacketHeader.RoomInfoUpdatedComposer], _client.Sent);
    }

    [Fact]
    public void AVisitorCannotSetTheCategory()
    {
        _room.OwnerId = 8;
        List<(uint, int, int, int)> saved = [];
        CategoryService(saved, "1").Save(_room, _client, 29, 1);
        Assert.Empty(saved);
    }

    [FoundationRuntimeDatabaseFact]
    public Task TheCategoryIsStoredForTheOwnerOnly() => FoundationRuntimeDatabase.Run((database, connection) =>
    {
        connection.Execute("INSERT INTO users (id, username) VALUES (7, 'Alice'); INSERT INTO rooms (id, owner, model_name) VALUES (42, 7, 'model_a')");
        var store = new RoomCategoryStore(database);
        store.Save(42, 8, 30, 1);
        Assert.Equal((0, 2), connection.QuerySingle<(int, int)>("SELECT category, trade_settings FROM rooms"));
        store.Save(42, 7, 30, 1);
        Assert.Equal((30, 1), connection.QuerySingle<(int, int)>("SELECT category, trade_settings FROM rooms"));

        return Task.CompletedTask;
    });

    private static RoomCategoryService CategoryService(List<(uint, int, int, int)> saved, string setting)
    {
        var store = Proxy<IRoomCategoryStore>((_, args) =>
        {
            saved.Add(((uint)args[0]!, (int)args[1]!, (int)args[2]!, (int)args[3]!));

            return null;
        });
        var navigator = Proxy<INavigatorManager>((_, args) =>
        {
            args[1] = (int)args[0]! switch
            {
                0 => new SearchResultList(0, "query", "query", "", true, 0, "", NavigatorViewMode.Regular, "query", "NOTHING", 0),
                28 => new SearchResultList(28, "hotel_view", "staff_rooms", "Staff Rooms", true, 0, "navigator.searches.administrator", NavigatorViewMode.Regular, "category", "SHOW_MORE", 0),
                29 => new SearchResultList(29, "hotel_view", "chat", "Chat", true, 0, "", NavigatorViewMode.Regular, "category", "SHOW_MORE", 0),
                _ => null
            };

            return args[1] != null;
        });

        return new(store, navigator, new TestRoomSettings(new() { ["room.category.enforce"] = setting }));
    }
}
