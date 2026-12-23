using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.DataFormat;
using Plus.HabboHotel.Items.Interactor;
using Plus.HabboHotel.Items.Wired.Configuration;
using Plus.HabboHotel.Items.Wired.Modern.Actions;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.Inventory.Furniture;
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

    [Theory]
    [InlineData("wf_act_toggle_state", true)]
    [InlineData("wf_act_toggle_state", false)]
    [InlineData("wf_act_toggle_to_rnd", true)]
    [InlineData("wf_act_toggle_to_rnd", false)]
    public void WiredTogglesOtherFurniButNotAWrappedGift(string action, bool sequenced)
    {
        for (var attempt = 0; attempt < 64; attempt++) {
            var gift = Furni(InteractionType.Gift, GiftText);

            Assert.False(Run(Toggle(action), action, gift, sequenced));
            Assert.Equal(GiftText, gift.LegacyDataString);
        }

        var other = Furni(InteractionType.None, "0");
        // A random toggle can pick the state the furni already has.
        Assert.Contains(Enumerable.Range(0, 64), _ => Run(Toggle(action), action, other, sequenced));
        Assert.Equal("1", other.LegacyDataString);

        static WiredConfiguration Toggle(string action)
            => new() { IntParams = action == "wf_act_toggle_state" ? [0, 100] : [100], SelectedItems = [1] };
    }

    // Snapshot of the furni itself, and a one-furni snapshot whose state goes to every other furni.
    [Theory]
    [InlineData(1u, true)]
    [InlineData(1u, false)]
    [InlineData(2u, true)]
    [InlineData(2u, false)]
    public void MatchToSnapshotChangesOtherFurniButNotAWrappedGift(uint snapshotOf, bool sequenced)
    {
        WiredConfiguration Configuration() => new()
        {
            IntParams = [1, 0, 0, 0, 100],
            SelectedItems = [snapshotOf],
            Snapshots = [new(snapshotOf, 5, 0, 0, 0, 0, "1")]
        };
        var gift = Furni(InteractionType.Gift, GiftText);
        var other = Furni(InteractionType.None, "0");

        Run(Configuration(), "wf_act_match_to_sshot", gift, sequenced);
        Run(Configuration(), "wf_act_match_to_sshot", other, sequenced);

        Assert.Equal(GiftText, gift.LegacyDataString);
        Assert.Equal("1", other.LegacyDataString);
    }

    [Fact]
    public void PluginsDoNotGetTheTextOfAWrappedGift()
    {
        Assert.Equal("", GamePlugins.Furni(Furni(InteractionType.Gift, GiftText)).State);
        Assert.Equal("1", GamePlugins.Furni(Furni(InteractionType.None, "1")).State);
    }

    private static bool Run(WiredConfiguration configuration, string action, Item item, bool sequenced)
        => new WiredMovementActions().Execute(action, configuration, [item], [], [],
            (_, _, _, _, _) => false, (_, _, _, _, _) => false, (target, state) => target.LegacyDataString = state,
            sequenced ? (target, nextState) =>
            {
                if (nextState(target.LegacyDataString) is not { } state) {
                    return false;
                }

                target.LegacyDataString = state;

                return true;
            }
    : null);

    private static InteractorGenericSwitch Switch() => new(TestItemRuntime.Quests, TestItemRuntime.Rewards);

    private static Item Furni(InteractionType type, string text) => new()
    {
        Id = 1,
        OwnerId = 7,
        Definition = new() { Id = 5, InteractionType = type, Modes = 2, Type = ItemType.Floor },
        ExtraData = new LegacyDataFormat { Data = text }
    };
}
