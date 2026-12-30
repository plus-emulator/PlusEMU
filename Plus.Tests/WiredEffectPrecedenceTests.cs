using System.Collections.Concurrent;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.Wired;
using Plus.HabboHotel.Items.Wired.Configuration;
using Plus.HabboHotel.Rooms;
using Xunit;

namespace Plus.Tests;

public sealed class WiredEffectPrecedenceTests
{
    private const string AdjustClock = "wf_act_adjust_clock";

    [Theory]
    [InlineData("wf_act_toggle_state", "wf_act_match_to_sshot")]
    [InlineData("wf_act_rel_mov", "wf_act_match_to_sshot")]
    [InlineData("wf_act_change_var_val", "wf_act_show_message")]
    [InlineData("wf_act_toggle_state", "wf_act_show_message")]
    [InlineData("wf_act_control_clock", "wf_act_give_score")]
    [InlineData("wf_act_control_clock", "wf_act_give_score_tm")]
    [InlineData("wf_act_give_var", "wf_act_remove_var")]
    [InlineData("wf_act_toggle_state", "wf_act_give_var")]
    [InlineData("wf_act_move_rotate", "wf_act_give_var")]
    [InlineData("wf_act_user_to_furni", "wf_act_give_var")]
    [InlineData("wf_act_furni_to_user", "wf_act_give_var")]
    [InlineData("wf_act_toggle_state", "wf_act_change_var_val")]
    [InlineData("wf_act_move_rotate", "wf_act_change_var_val")]
    [InlineData("wf_act_user_to_furni", "wf_act_change_var_val")]
    [InlineData("wf_act_furni_to_user", "wf_act_change_var_val")]
    [InlineData("wf_act_toggle_state", "wf_act_user_to_furni")]
    [InlineData("wf_act_move_rotate", "wf_act_user_to_furni")]
    public void ConstrainedPairRunsInItsFixedOrderFromEveryStart(string earlier, string later)
    {
        Assert.Equal([0, 1], Ranks([0, 1], Named(earlier), Named(later)));
        Assert.Equal([0, 1], Ranks([1, 0], Named(earlier), Named(later)));
        Assert.Equal([1, 0], Ranks([0, 1], Named(later), Named(earlier)));
        Assert.Equal([1, 0], Ranks([1, 0], Named(later), Named(earlier)));
    }

    [Theory]
    [InlineData("wf_act_toggle_state", "wf_act_rel_mov")]
    [InlineData("wf_act_change_var_val", "wf_act_rel_mov")]
    [InlineData("wf_act_match_to_sshot", "wf_act_show_message")]
    [InlineData("wf_act_show_message", "wf_act_show_message")]
    [InlineData("test_a", "test_b")]
    public void FreePairKeepsTheGivenOrder(string first, string second)
    {
        Assert.Equal([0, 1], Ranks([0, 1], Named(first), Named(second)));
        Assert.Equal([1, 0], Ranks([1, 0], Named(first), Named(second)));
    }

    [Fact]
    public void ConstrainedEffectMovesJustBehindTheEffectItFollows()
    {
        Assert.Equal([2, 0, 1, 3],
            Ranks([0, 1, 2, 3], Named("wf_act_match_to_sshot"), Named("test_a"), Named("wf_act_toggle_state"), Named("test_b")));
    }

    [Fact]
    public void ConstrainedEffectWaitsForTheLastOfSeveralEarlierEffects()
    {
        Assert.Equal([3, 0, 1, 2],
            Ranks([0, 1, 2, 3], Named("wf_act_show_message"), Named("wf_act_toggle_state"), Named("test_a"), Named("wf_act_change_var_val")));
    }

    [Fact]
    public void RanksDecideTheStartOrderInsteadOfTheEffectIndex()
    {
        // The start order is match, b, toggle, a.
        Assert.Equal([3, 1, 0, 2],
            Ranks([3, 2, 1, 0], Named("test_a"), Named("wf_act_toggle_state"), Named("test_b"), Named("wf_act_match_to_sshot")));
    }

    // Each of two equal effects moves just behind the shared earlier effect, so the one moved last runs first.
    [Fact]
    public void TwoEqualEffectsSwapWhenBothMoveBehindTheSameEffect()
    {
        Assert.Equal([2, 1, 0],
            Ranks([0, 1, 2], Named("wf_act_show_message"), Named("wf_act_show_message"), Named("wf_act_toggle_state")));
    }

    [Fact]
    public void ChainSettlesWhenALaterMoveBreaksAnEarlierPair()
    {
        Assert.Equal([2, 1, 0],
            Ranks([0, 1, 2], Named("wf_act_remove_var"), Named("wf_act_give_var"), Named("wf_act_toggle_state")));
    }

    [Fact]
    public void AdjustClockRunsIncreaseThenDecreaseThenSet()
    {
        Assert.Equal([2, 1, 0], Ranks([0, 1, 2], Named(AdjustClock, 2), Named(AdjustClock, 1), Named(AdjustClock, 0)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void TwoAdjustClocksOfOneOperationKeepTheGivenOrder(int operation)
    {
        Assert.Equal([0, 1], Ranks([0, 1], Named(AdjustClock, operation), Named(AdjustClock, operation)));
        Assert.Equal([1, 0], Ranks([1, 0], Named(AdjustClock, operation), Named(AdjustClock, operation)));
    }

    [Fact]
    public void LegacyBoxesFollowTheRulesOfTheirCanonicalName()
    {
        Assert.Equal([1, 0], Ranks([0, 1], new LegacyBox(WiredBoxType.EffectMatchPosition), new LegacyBox(WiredBoxType.EffectToggleFurniState)));
        Assert.Equal([1, 0], Ranks([0, 1], new LegacyBox(WiredBoxType.EffectShowMessage), Named("wf_act_change_var_val")));
    }

    [Fact]
    public void ASingleEffectRunsFirst() => Assert.Equal([0], Ranks([5], Named("wf_act_show_message")));

    [Fact]
    public void EachBoxIsLookedUpOnceHoweverManyEffectsMove()
    {
        LegacyBox[] boxes =
        [
            new(WiredBoxType.EffectMatchPosition), new(WiredBoxType.EffectShowMessage),
            new(WiredBoxType.EffectMatchPosition), new(WiredBoxType.EffectToggleFurniState)
        ];

        Assert.Equal([3, 2, 1, 0], Ranks([0, 1, 2, 3], boxes));
        Assert.All(boxes, box => Assert.Equal(1, box.TypeReads));
    }

    [Fact]
    public void KeyKeepsAdjustClockOperationsApart()
    {
        var increase = WiredEffectPrecedence.KeyOf(Named(AdjustClock, 0));
        var decrease = WiredEffectPrecedence.KeyOf(Named(AdjustClock, 1));
        var set = WiredEffectPrecedence.KeyOf(Named(AdjustClock, 2));

        Assert.Equal(AdjustClock, increase);
        Assert.Equal(3, new HashSet<string> { increase, decrease, set }.Count);
        Assert.Equal(AdjustClock, WiredEffectPrecedence.KeyOf(Named(AdjustClock)));
        Assert.Equal(AdjustClock, WiredEffectPrecedence.KeyOf(Named(AdjustClock, 3)));
        Assert.Equal("wf_act_toggle_state", WiredEffectPrecedence.KeyOf(Named("wf_act_toggle_state", 1)));
    }

    [Fact]
    public void KeyOfAnUnknownLegacyBoxIsEmpty() => Assert.Equal("", WiredEffectPrecedence.KeyOf(new LegacyBox(WiredBoxType.None)));

    private static int[] Ranks(int[] ranks, params IWiredItem[] boxes)
    {
        WiredEffectPrecedence.Apply(boxes.Select(box => (box, 0L)).ToArray(), ranks);

        return ranks;
    }

    private static ConfiguredBox Named(string name, params int[] parameters) =>
        new(new(name, WiredBoxCategory.Action, 0, "test"), new() { IntParams = [.. parameters] });

    private class LegacyBox(WiredBoxType type) : IWiredItem
    {
        public Room Instance { get; set; } = null!;
        public Item Item { get; set; } = null!;
        public int TypeReads { get; private set; }
        public WiredBoxType Type
        {
            get
            {
                TypeReads++;

                return type;
            }
        }
        public ConcurrentDictionary<uint, Item> SetItems { get; set; } = new();
        public string StringData { get; set; } = "";
        public bool BoolData { get; set; }
        public string ItemsData { get; set; } = "";
        public void HandleSave(IIncomingPacket packet) => throw new NotSupportedException();
        public bool Execute(params object[] arguments) => throw new NotSupportedException();
    }

    private sealed class ConfiguredBox(WiredBoxDescriptor descriptor, WiredConfiguration configuration)
        : LegacyBox(WiredBoxType.None), IWiredConfiguredItem
    {
        public WiredBoxDescriptor Descriptor => descriptor;
        public WiredConfiguration Configuration => configuration;
        public bool TryValidateConfiguration(WiredConfiguration proposed, out WiredConfiguration validated, out string error) =>
            throw new NotSupportedException();
        public void ApplyConfiguration(WiredConfiguration validated) => throw new NotSupportedException();
    }
}
