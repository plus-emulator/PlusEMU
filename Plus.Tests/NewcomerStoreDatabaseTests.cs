using Dapper;
using MySqlConnector;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Users.Newcomers;
using Xunit;

namespace Plus.Tests;

public sealed class NewcomerStoreDatabaseTests
{
    [FoundationRuntimeDatabaseFact]
    public Task TheHotelOffersTheThreeRoomsAndEveryFurniExists() => FoundationRuntimeDatabase.Run((database, connection) =>
    {
        var store = new NewcomerStore(database, new ItemFactory());

        Assert.Equal((17 + 4, 31 + 4, 19 + 5), (store.FindRoom("10")!.Items.Count, store.FindRoom("11")!.Items.Count, store.FindRoom("12")!.Items.Count));
        Assert.Equal(("model_h", "2403", "610", "0.0", 75), Look(store.FindRoom("10")!));
        Assert.Equal(("newcomer_11", "3104", "307", "1.10", 75), Look(store.FindRoom("11")!));
        Assert.Null(store.FindRoom("13"));
        Assert.Empty(connection.Query<string>("SELECT item_name FROM newcomer_room_items LEFT JOIN furniture USING (item_name) WHERE furniture.id IS NULL"));
        connection.Execute("UPDATE newcomer_rooms SET enabled = 0 WHERE type = '12'");
        Assert.Null(store.FindRoom("12"));

        return Task.CompletedTask;
    });

    [FoundationRuntimeDatabaseFact]
    public Task AnAccountStartsWithBothStepsAndMovesIntoARoomOfItsOwn() => FoundationRuntimeDatabase.Run((database, connection) =>
    {
        var store = new NewcomerStore(database, new ItemFactory());
        connection.Execute("INSERT INTO users (id, username) VALUES (7, 'Newbie'); INSERT INTO users_settings (user_id) VALUES (7); " +
                           "INSERT INTO rooms (id, roomtype, caption, owner, model_name) VALUES (501, 'private', 'Room', 7, 'newcomer_11')");
        Assert.Equal(NewcomerSteps.Style | NewcomerSteps.Room, Steps(connection));

        var room = store.FindRoom("11")!;
        var chair = new ItemDefinition { Id = connection.QuerySingle<uint>("SELECT id FROM furniture WHERE item_name = 'rela_nt_hchair'"), ItemName = "rela_nt_hchair" };
        store.MoveIn(7, 501, room, [(chair, room.Items.First(item => item.ItemName == "rela_nt_hchair"))]);

        Assert.Equal(NewcomerSteps.Style, Steps(connection));
        Assert.Equal(501u, connection.QuerySingle<uint>("SELECT home_room FROM users_settings WHERE user_id = 7"));
        Assert.Equal((7, 501u, 4, 9, 4), connection.QuerySingle<(int, uint, int, int, int)>("SELECT user_id, room_id, x, y, rot FROM items"));
        Assert.Equal("model_bc_501", connection.QuerySingle<string>("SELECT model_name FROM rooms WHERE id = 501"));
        Assert.Equal(1, connection.QuerySingle<int>("SELECT COUNT(*) FROM room_models WHERE id = 'model_bc_501' AND custom = 1"));

        store.Finish(7, NewcomerSteps.Style);
        Assert.Equal(NewcomerSteps.None, Steps(connection));

        return Task.CompletedTask;
    });

    private static NewcomerSteps Steps(MySqlConnection connection) => connection.QuerySingle<NewcomerSteps>("SELECT newcomer_steps FROM users WHERE id = 7");

    private static (string, string, string, string, int) Look(NewcomerRoom room) => (room.ModelName, room.Wallpaper, room.Floor, room.Landscape, room.UsersMax);
}
