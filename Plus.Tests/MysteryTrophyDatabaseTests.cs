using Dapper;
using Plus.HabboHotel.Items.MysteryTrophies;
using Xunit;

namespace Plus.Tests;

public sealed class MysteryTrophyDatabaseTests
{
    [FoundationRuntimeDatabaseFact]
    public Task AMysteryTrophyGivesOnePrize() => FoundationRuntimeDatabase.Run((database, connection) =>
    {
        connection.Execute(File.ReadAllText(HabbiconPacketTests.Repo("Database/Migrations/230_SmallFeatures.sql")));
        connection.Execute("""
            INSERT INTO users (id, username) VALUES (7, 'Alice');
            INSERT INTO rooms (id, caption, owner, model_name) VALUES (42, 'Room', 7, 'model_a');
            INSERT INTO items (id, base_item, user_id, room_id, x, y, z, wall_pos, rot, extra_data) VALUES (60, 1000000755, 7, 42, 3, 4, 1.5, '', 2, '')
            """);
        var store = new MysteryTrophyStore(database);
        Assert.Equal(["prizetrophy_fballbrazil*1", "prizetrophy_fballbrazil*2", "prizetrophy_fballbrazil*3"], store.Prizes().Select(prize => prize.ItemName));
        Assert.Equal("mystery_trophy", connection.QuerySingle<string>("SELECT interaction_type FROM furniture WHERE item_name = 'gift_mysterytrophy'"));
        Assert.Equal("sticky_pole", connection.QuerySingle<string>("SELECT interaction_type FROM furniture WHERE item_name = 'note_tag'"));

        var opening = new MysteryTrophyOpening(60, 1000000755, 7, 42, 3, 4, 1.5, 2, 1000000752, "text");
        Assert.Null(store.Open(opening with { OwnerId = 8 }));
        var prizeId = store.Open(opening);
        Assert.Null(store.Open(opening));
        Assert.Equal((prizeId, 1000000752u, 7, 42u, 3, 4, 1.5, 2, "text"),
            connection.QuerySingle<(uint?, uint, int, uint, int, int, double, int, string)>("SELECT id, base_item, user_id, room_id, x, y, z, rot, extra_data FROM items"));

        return Task.CompletedTask;
    });
}
