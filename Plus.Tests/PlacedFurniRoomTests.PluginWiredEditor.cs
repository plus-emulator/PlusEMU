using Plus.Communication.Packets.Outgoing;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.Wired.Configuration;
using Xunit;

namespace Plus.Tests;

// The editor of a plugin box opens and saves through the same packets as a built-in box.
public partial class PlacedFurniRoomTests
{
    [Fact]
    public async Task ThePlayerOpensAndSavesTheEditorOfAPluginBox()
    {
        using var boxes = new PluginBoxes();
        var name = boxes.Add(WiredBoxCategory.Action);
        var (box, store) = CanonicalBox(name, null);
        Assert.IsType<Plus.HabboHotel.Items.Wired.Plugins.WiredPluginEffect>(box);

        box.Item.Interactor.OnTrigger(_client, box.Item, 0, true);

        Assert.Contains(ServerPacketHeader.WiredEffectConfigComposer, _client.Sent);

        await CanonicalHandler().Parse(_client, ClientPacket(601, 2, 5, 6, "", 0, 0, 0, 0, 0, 0));
        await CanonicalHandler().Parse(_client, ClientPacket(601, 2, 99, 6, "", 0, 0, 0, 0, 0, 0));

        Assert.Equal([5, 6], Assert.Single(store.Saves).IntParams.ToArray());
        Assert.Equal([5, 6], box.Configuration.IntParams.ToArray());
    }
}
