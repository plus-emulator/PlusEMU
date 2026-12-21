using Plus.Communication.Packets.Incoming.Rooms.Engine;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.Wired;
using Plus.HabboHotel.Quests;
using Xunit;

namespace Plus.Tests;

public partial class PlacedFurniRoomTests
{
    private Item PlaceLoveRandomizer()
    {
        var randomizer = Furni(270, InteractionType.LoveShuffler, WiredBoxType.None);
        randomizer.Definition.Modes = 5;
        randomizer.Definition.ItemName = "val_randomizer";
        randomizer.ExtraData = FurniExtraData.Load(randomizer.Definition, "-1", keepLegacy: true);
        Assert.True(_room.GetRoomItemHandler().SetFloorItem(null, randomizer, 2, 2, 0, true, false, false));

        return randomizer;
    }

    private SetRandomStateEvent RandomState() =>
        new(new FurnitureUseService(new FurnitureUseStore(_database), Proxy<IQuestManager>((_, _) => null)));

    // The client asks for a random state with its own message. The server starts the randomizer just like a use.
    [Fact]
    public async Task SetRandomStateStartsTheLoveRandomizer()
    {
        AdmitOwner();
        var randomizer = PlaceLoveRandomizer();

        await RandomState().Parse(_room, _client, ClientPacket((int)randomizer.Id, 0));

        Assert.Equal("0", randomizer.LegacyDataString);
    }

    [Fact]
    public async Task SetRandomStateWithoutRightsChangesNothing()
    {
        var visitor = new TestClient();
        Admit(visitor, 9, "visitor");
        var randomizer = PlaceLoveRandomizer();

        await RandomState().Parse(_room, visitor, ClientPacket((int)randomizer.Id, 0));

        Assert.Equal("-1", randomizer.LegacyDataString);
    }
}
