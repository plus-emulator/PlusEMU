using Dapper;
using Plus.Communication.Packets.Incoming.Rooms.Furni;
using Plus.Communication.Packets.Outgoing;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Users;
using Xunit;

namespace Plus.Tests;

public sealed class TeleportRelinkTests
{
    [Theory]
    [InlineData(1, 2, true)]
    [InlineData(1, 1, false)]
    [InlineData(1, 3, false)]
    [InlineData(1, 4, false)]
    [InlineData(1, 99, false)]
    public async Task OnlyTwoOwnTeleportersOfTheRoomArePaired(int first, int second, bool paired)
    {
        var room = TestRoomWithFurni.Create(5);
        TestRoomWithFurni.Place(room, 1, 7, InteractionType.Teleport);
        TestRoomWithFurni.Place(room, 2, 7, InteractionType.Teleport);
        TestRoomWithFurni.Place(room, 3, 8, InteractionType.Teleport);
        TestRoomWithFurni.Place(room, 4, 7, InteractionType.None);
        var (client, sent) = HabbiconTestSupport.Client(new Habbo { Id = 7 });
        TestRoomWithFurni.Enter(room, client);
        List<(int, uint, uint, uint)> calls = [];
        var store = CatalogSnapshotTestSupport.Proxy<IItemTravelStore>((method, args) =>
        {
            Assert.Equal(nameof(IItemTravelStore.Relink), method);
            calls.Add(((int)args[0]!, (uint)args[1]!, (uint)args[2]!, (uint)args[3]!));

            return true;
        });

        await new RelinkTeleportersEvent(new TeleportRelinkService(store)).Parse(room, client, HabbiconTestSupport.Incoming(first, second));

        var (header, payload) = Assert.Single(sent);
        Assert.Equal(ServerPacketHeader.TeleportRelinkResultComposer, header);
        Assert.Equal([0, (byte)(paired ? 0 : 1)], payload);
        Assert.Equal(paired ? [(7, 5u, 1u, 2u)] : [], calls);
    }

    [FoundationRuntimeDatabaseFact]
    public Task AnOldPartnerIsFreedAndBothWaysAreStored() => FoundationRuntimeDatabase.Run((database, connection) =>
    {
        connection.Execute("INSERT INTO users (id, username) VALUES (7, 'One'), (8, 'Two'); INSERT INTO rooms (id, owner, model_name) VALUES (5, 7, 'model_a')");
        connection.Execute("INSERT INTO furniture (id, item_name, public_name, interaction_type) VALUES (2000000001, 'tele', 'tele', 'teleport'), (2000000002, 'chair', 'chair', 'default')");
        connection.Execute("""
            INSERT INTO items (id, base_item, user_id, room_id, extra_data, wall_pos) VALUES
                (1, 2000000001, 7, 5, '', ''), (2, 2000000001, 7, 5, '', ''), (3, 2000000001, 7, 5, '', ''), (4, 2000000001, 7, 0, '', ''),
                (5, 2000000001, 8, 5, '', ''), (6, 2000000002, 7, 5, '', '')
            """);
        connection.Execute("INSERT INTO room_items_tele_links (tele_one_id, tele_two_id) VALUES (1, 4), (4, 1), (2, 3), (3, 2)");
        IItemTravelStore store = new ItemTravelStore(database);

        Assert.False(store.Relink(7, 5, 1, 4));
        Assert.False(store.Relink(7, 5, 1, 5));
        Assert.False(store.Relink(7, 5, 1, 6));
        Assert.Equal(4u, store.FindLinkedTeleporter(1));
        Assert.True(store.Relink(7, 5, 1, 2));
        Assert.Equal([(1u, 2u), (2u, 1u)], connection.Query<(uint, uint)>("SELECT tele_one_id, tele_two_id FROM room_items_tele_links ORDER BY tele_one_id"));

        return Task.CompletedTask;
    });
}
