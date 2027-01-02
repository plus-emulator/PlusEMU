using Plus.Communication.Packets;
using Plus.Communication.Packets.Outgoing.Help;
using Plus.HabboHotel.Helpers;
using Plus.HabboHotel.Permissions;
using Xunit;

namespace Plus.Tests;

public sealed class HelperDutyServiceTests
{
    private const HelperDuties Everything = HelperDuties.Tours | HelperDuties.Help | HelperDuties.ChatReviews;
    private readonly HelperHotel _hotel = new();

    [Fact]
    public void AHelperGoesOnAndOffDutyForTheChosenWork()
    {
        var helper = _hotel.Player(1, "Helper", PermissionKeys.HelperTool, PermissionKeys.HelperChatReviews);

        _hotel.Duty.Update(helper.Client, true, Everything);
        helper.Receives(new GuideOnDutyStatusComposer(true, new(1, 1, 1)));
        _hotel.Duty.Update(helper.Client, true, HelperDuties.Help);
        helper.Receives(new GuideOnDutyStatusComposer(true, new(0, 1, 0)));
        _hotel.Duty.Update(helper.Client, true, HelperDuties.None);
        helper.Receives(new GuideOnDutyStatusComposer(false, default));
        _hotel.Duty.Update(helper.Client, true, Everything);
        helper.Sent.Clear();
        _hotel.Duty.Update(helper.Client, false, Everything);
        helper.Receives(new GuideOnDutyStatusComposer(false, default));
    }

    [Fact]
    public void WithoutThePerkNobodyGoesOnDuty()
    {
        var player = _hotel.Player(1, "Player");
        _hotel.Duty.Update(player.Client, true, Everything);
        player.Receives(new GuideOnDutyStatusComposer(false, default));

        var helper = _hotel.Player(2, "Helper", PermissionKeys.HelperTool);
        _hotel.Duty.Update(helper.Client, true, Everything);
        helper.Receives(new GuideOnDutyStatusComposer(true, new(1, 1, 0)));

        _hotel.Settings["helpers.enabled"] = "0";
        _hotel.Duty.Update(helper.Client, true, Everything);
        helper.Receives(new GuideOnDutyStatusComposer(false, default));
    }

    [Fact]
    public void GoingOffDutyRefusesAnOfferButKeepsASession()
    {
        var helper = _hotel.Helper(1, "Helper");
        var second = _hotel.Helper(2, "Second");
        var asker = _hotel.Player(10, "Asker");
        _hotel.Help.Ask(asker.Client, 1, "How do I move my furni?");
        helper.Sent.Clear();

        _hotel.Duty.Update(helper.Client, false, Everything);
        helper.Receives(new GuideSessionDetachedComposer(), new GuideOnDutyStatusComposer(false, new(1, 1, 1)));
        _hotel.Help.Decide(second.Client, true);
        second.Sent.Clear();

        _hotel.Duty.Update(second.Client, false, Everything);
        second.Receives(new GuideOnDutyStatusComposer(true, new(1, 1, 1)));
    }

    [Fact]
    public void AWaitingRequestGoesToAHelperWhoComesOnDuty()
    {
        var busy = _hotel.Helper(1, "Busy");
        var first = _hotel.Player(10, "First");
        _hotel.Help.Ask(first.Client, 1, "How do I move my furni?");
        _hotel.Help.Decide(busy.Client, true);
        var second = _hotel.Player(11, "Second");
        _hotel.Help.Ask(second.Client, 1, "Where is the catalogue?");

        var helper = _hotel.Player(2, "Helper", PermissionKeys.HelperTool);
        _hotel.Duty.Update(helper.Client, true, HelperDuties.Help);

        helper.Receives(new GuideOnDutyStatusComposer(true, new(1, 2, 1)),
            new GuideSessionAttachedComposer(true, HelpRequestType.Help, "Where is the catalogue?", 30));
    }

    [Fact]
    public void TheMinutesOnDutyCount()
    {
        var helper = _hotel.Helper(1, "Helper");
        _hotel.Pass(301);
        Assert.Equal([(1, "ACH_GuideOnDutyPresence", 5)], _hotel.Achievements);

        _hotel.Pass(125);
        _hotel.Duty.Update(helper.Client, false, HelperDuties.None);
        Assert.Equal((1, "ACH_GuideOnDutyPresence", 2), _hotel.Achievements[^1]);
    }

    [Fact]
    public void ALostHelperLeavesTheRoster()
    {
        _hotel.Helper(1, "Helper").Disconnect();
        _hotel.Pass(1);

        Assert.Equal(default, _hotel.Roster.Counts);
    }
}
