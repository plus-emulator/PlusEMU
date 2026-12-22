using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.DataFormat;
using Plus.HabboHotel.Items.Interactor;
using Plus.HabboHotel.Users;
using Plus.Plugins;
using Xunit;

namespace Plus.Tests;

public sealed class WrappedGiftStateTests
{
    private const string GiftText = "7\u0005Enjoy\u00051\u00050\u00050\u0005Sender\u0005hd-180-1";

    [Fact]
    public void UsingAWrappedGiftKeepsItsContents()
    {
        var gift = Furni(InteractionType.Gift, GiftText);
        var (client, _) = HabbiconTestSupport.Client(new Habbo { Id = 7, Username = "owner" });

        Switch().OnTrigger(client, gift, 0, true);

        Assert.Equal(GiftText, gift.LegacyDataString);
    }

    [Fact]
    public void WiredKeepsTheContentsOfAWrappedGift()
    {
        var gift = Furni(InteractionType.Gift, "1");

        Switch().OnWiredTrigger(gift);

        Assert.Equal("1", gift.LegacyDataString);
    }

    [Fact]
    public void PluginsDoNotGetTheTextOfAWrappedGift()
    {
        Assert.Equal("", GamePlugins.Furni(Furni(InteractionType.Gift, GiftText)).State);
        Assert.Equal("1", GamePlugins.Furni(Furni(InteractionType.None, "1")).State);
    }

    private static InteractorGenericSwitch Switch() => new(TestItemRuntime.Quests, TestItemRuntime.Rewards);

    private static Item Furni(InteractionType type, string text) => new()
    {
        Id = 1,
        OwnerId = 7,
        Definition = new() { Id = 5, InteractionType = type, Modes = 2 },
        ExtraData = new LegacyDataFormat { Data = text }
    };
}
