using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using Plus.Communication.Packets;
using Plus.Communication.Packets.Incoming.Groups;
using Plus.Communication.Packets.Incoming.Rooms.Furni.Wired;
using Plus.Communication.Packets.Outgoing;
using Plus.Core.Settings;
using Plus.HabboHotel.Cache;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Groups;
using Plus.HabboHotel.Items.Interactor;
using Plus.HabboHotel.Items.Wired;
using Plus.HabboHotel.Items.Wired.Configuration;
using Plus.HabboHotel.Moderation;
using Plus.HabboHotel.Quests;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.Chat;
using Plus.HabboHotel.Rooms.Chat.Commands;
using Plus.HabboHotel.Rooms.Chat.Logs;
using Plus.HabboHotel.Rooms.Chat.Styles;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.Authentication;
using Xunit;

namespace Plus.Tests;

// The group wired boxes, saved through the editor's raw save packets and run by the real room cycle: Invite to Group, Remove from
// Group and the Group Membership trigger, which fires on every way a user joins or leaves a group.
public partial class PlacedFurniRoomTests
{
    private const uint GroupSpeech = 951, GroupBoxId = 952, GroupMessage = 953, WiredLeaveSpeech = 954, WiredLeaveBox = 955;
    private const int OwnGroup = 9, OtherGroup = 10;
    private const string NotOwned = "wiredfurni.error.group_not_owned";
    private const string OwnerOnly = "wiredfurni.error.owner_only";
    private SpeechClock? _groupClock;

    [Fact]
    public void GroupBoxesUseHabbosCodesAndDefaults()
    {
        foreach (var (name, category, code, defaults) in new[]
                 {
                     ("wf_act_invite_group", WiredBoxCategory.Action, 65, new[] { 0 }),
                     ("wf_act_remove_group", WiredBoxCategory.Action, 66, new[] { 0, 0 }),
                     ("wf_trg_group_membership", WiredBoxCategory.Trigger, 31, new[] { 0 })
                 }) {
            Assert.True(WiredBoxRegistry.TryGet(name, out var descriptor), name);
            Assert.Equal((category, code), (descriptor.Category, descriptor.EditorCode));
            Assert.True(WiredNativeEditorProjection.Supports(name));
            Assert.Equal(defaults, WiredNativeEditorProjection.DefaultNative(descriptor).OwnedIntParams.ToArray());
            Assert.Equal("", WiredNativeEditorProjection.DefaultNative(descriptor).Text);
            Assert.NotNull(WiredNativeEditorProjection.DefaultRuntime(1, descriptor));
        }
    }

    [Theory]
    [InlineData("wf_act_invite_group", OwnGroup, "saved")]
    [InlineData("wf_act_invite_group", 0, NotOwned)]
    [InlineData("wf_act_invite_group", -1, NotOwned)]
    [InlineData("wf_act_invite_group", OtherGroup, NotOwned)]
    [InlineData("wf_act_invite_group", 77, NotOwned)]
    [InlineData("wf_act_remove_group", OwnGroup, "saved")]
    [InlineData("wf_act_remove_group", 0, NotOwned)]
    [InlineData("wf_act_remove_group", OtherGroup, NotOwned)]
    [InlineData("wf_act_remove_group", 77, NotOwned)]
    public async Task AGroupEffectSavesOnlyAGroupTheEditorOwns(string box, int groupId, string answer)
    {
        GroupHotel();

        Assert.Equal(answer, await SaveGroupEffect(box, groupId));
    }

    [Fact]
    public async Task ARefusedGroupKeepsTheSavedSettings()
    {
        GroupHotel();
        await SaveGroupEffect("wf_act_invite_group", OwnGroup);

        Assert.Equal(NotOwned, await SaveGroupBox(GroupBoxId, [OtherGroup]));

        Assert.Equal(new[] { OwnGroup }, StoredGroupBox(GroupBoxId).OwnedIntParams.ToArray());
    }

    [Theory]
    [InlineData("wf_act_invite_group", new int[0], NotOwned, null)]
    [InlineData("wf_act_invite_group", new[] { OwnGroup, 7 }, "saved", new[] { OwnGroup })]
    [InlineData("wf_act_remove_group", new[] { OwnGroup }, "saved", new[] { OwnGroup, 0 })]
    [InlineData("wf_act_remove_group", new[] { OwnGroup, 2 }, "saved", new[] { OwnGroup, 1 })]
    [InlineData("wf_act_remove_group", new[] { OwnGroup, -1 }, "saved", new[] { OwnGroup, 1 })]
    [InlineData("wf_act_remove_group", new[] { OwnGroup, 1, 9 }, "saved", new[] { OwnGroup, 1 })]
    public async Task AGroupEffectStoresItsIntsLikeHabbo(string box, int[] ints, string answer, int[]? stored)
    {
        GroupHotel();
        PlaceGroupBox(GroupBoxId, box, 1, 1, 1);

        Assert.Equal(answer, await SaveGroupBox(GroupBoxId, ints, "hello"));

        if (stored != null) {
            Assert.Equal((string.Join(',', stored), ""), (string.Join(',', StoredGroupBox(GroupBoxId).OwnedIntParams), StoredGroupBox(GroupBoxId).Text));
        }
    }

    [Theory]
    [InlineData(OtherGroup, 121, new int[0], new[] { 0 }, "", "wiredfurni.error.invalid_delay")]
    [InlineData(OwnGroup, 120, new int[0], new int[0], "", "saved")]
    [InlineData(OtherGroup, 0, new int[0], new[] { 200, 0 }, "", "wiredfurni.error.invalid_user_source_count")]
    [InlineData(OtherGroup, 0, new[] { 100 }, new[] { 0 }, "", "wiredfurni.error.invalid_furni_source_count")]
    [InlineData(OwnGroup, 0, new[] { 100 }, new[] { 0 }, "0", "wiredfurni.error.invalid_variable_count")]
    public async Task AGroupEffectChecksDelayAndSourcesBeforeTheGroup(int groupId, int delay, int[] furni, int[] users, string variable, string answer)
    {
        GroupHotel();
        PlaceGroupBox(GroupBoxId, "wf_act_remove_group", 1, 1, 1);

        Assert.Equal(answer, await SaveGroupBox(GroupBoxId, [groupId, 0], delay: delay, furni: furni, users: users, variables: variable.Length == 0 ? [] : [variable]));

        if (answer == "saved") {
            Assert.Equal(new[] { 0 }, StoredGroupBox(GroupBoxId).UserSourceTypes.ToArray());
        }
    }

    [Theory]
    [InlineData("wf_act_remove_group", new[] { OwnGroup, 0 }, "")]
    [InlineData("wf_trg_group_membership", new[] { 0 }, "9")]
    public async Task AGroupBoxKeepsAFurniPick(string box, int[] ints, string text)
    {
        GroupHotel();
        PlaceGroupBox(GroupSpeech, box, 1, 1, 0);
        PlaceGroupBox(GroupMessage, "wf_act_show_message", 1, 1, 1);

        Assert.Equal("saved", await SaveGroupBox(GroupSpeech, ints, text, users: box == "wf_trg_group_membership" ? [] : [0], picks: [(int)GroupMessage]));

        Assert.Equal(GroupMessage, Assert.Single(StoredGroupBox(GroupSpeech).PrimaryItems).ItemId);
    }

    [Fact]
    public async Task AGroupEffectReportsAnUnknownUserSource()
    {
        GroupHotel();
        PlaceGroupBox(GroupBoxId, "wf_act_invite_group", 1, 1, 1);

        await SaveGroupBox(GroupBoxId, [OwnGroup], users: [5]);

        var report = new GroupWireReader(Assert.Single(_client.Packets, packet => packet.Header == ServerPacketHeader.ErrorReportComposer).Body);
        Assert.Equal((3051, 1), (report.Int(), report.Int()));
    }

    [Theory]
    [InlineData("wf_act_invite_group", new[] { OwnGroup }, OwnerOnly)]
    [InlineData("wf_act_remove_group", new[] { 0, 0 }, OwnerOnly)]
    [InlineData("wf_trg_group_membership", new[] { 0 }, "saved")]
    public async Task OnlyTheOwnerOfAGroupEffectReadsAndChangesIt(string box, int[] ints, string answer)
    {
        GroupHotel();
        PlaceGroupBox(GroupBoxId, box, 1, 1, 1);
        GetBox(GroupBoxId).Item.UserId = 8;
        _client.Packets.Clear();

        new InteractorWired().OnTrigger(_client, GetBox(GroupBoxId).Item, 0, true);

        Assert.Equal(answer == OwnerOnly ? OwnerOnly : "dropped", SaveAnswer());
        Assert.Equal(answer, await SaveGroupBox(GroupBoxId, ints, users: box == "wf_trg_group_membership" ? [] : [0]));
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("9", "9")]
    [InlineData("10", "10")]
    [InlineData("77", "77")]
    [InlineData("0", "0")]
    [InlineData("-1", "-1")]
    [InlineData("+631490", "631490")]
    [InlineData("0631490", "631490")]
    [InlineData("2147483648", "2147483648")]
    [InlineData("abc", "")]
    [InlineData(" 631490 ", "")]
    [InlineData("631490.0", "")]
    [InlineData("12345678901234567890", "")]
    public async Task TheMembershipTriggerSavesAnyGroupAsAPlainNumber(string text, string stored)
    {
        GroupHotel();

        Assert.Equal("saved", await SaveMembershipTrigger(text, 1));

        Assert.Equal((stored, "1"), (StoredGroupBox(GroupSpeech).Text, string.Join(',', StoredGroupBox(GroupSpeech).OwnedIntParams)));
    }

    [Theory]
    [InlineData(new int[0], 0)]
    [InlineData(new[] { 2 }, 1)]
    [InlineData(new[] { 99 }, 1)]
    [InlineData(new[] { -1 }, 0)]
    [InlineData(new[] { 1, 5 }, 1)]
    public async Task TheMembershipTriggerKeepsOneChangeOfZeroOrOne(int[] ints, int stored)
    {
        GroupHotel();
        PlaceGroupBox(GroupSpeech, "wf_trg_group_membership", 1, 1, 0);

        Assert.Equal("saved", await SaveGroupBox(GroupSpeech, ints, "9", users: []));

        Assert.Equal(new[] { stored }, StoredGroupBox(GroupSpeech).OwnedIntParams.ToArray());
    }

    [Fact]
    public async Task SavedGroupBoxesLoadBackFromTheirStoredRows()
    {
        GroupHotel();
        await SaveGroupEffect("wf_act_remove_group", OwnGroup, cancel: 0);

        var row = WiredConfigurationStore.DecodeRow(GroupBoxId, "wf_act_remove_group", JsonSerializer.Serialize(StoredGroupBox(GroupBoxId)));

        Assert.Equal(new[] { OwnGroup, 0 }, Assert.IsType<WiredConfiguration>(row).IntParams.ToArray());
    }

    [Fact]
    public void ARowWithoutAGroupStillLoads()
    {
        Assert.True(WiredBoxRegistry.TryGet("wf_act_invite_group", out var descriptor));
        var json = JsonSerializer.Serialize(WiredNativeEditorProjection.DefaultNative(descriptor));

        Assert.Equal(new[] { 0 }, Assert.IsType<WiredConfiguration>(WiredConfigurationStore.DecodeRow(1, "wf_act_invite_group", json)).IntParams.ToArray());
    }

    [Theory]
    [InlineData("wf_act_invite_group", true)]
    [InlineData("wf_act_invite_group", false)]
    [InlineData("wf_act_remove_group", true)]
    public void AGroupEffectOpensWithTheGroupsTheEditorOwns(string box, bool owns)
    {
        var hotel = GroupHotel();
        PlaceGroupBox(GroupBoxId, box, 1, 1, 1);

        if (!owns) {
            hotel.Groups.Remove(OwnGroup);
        }

        var opened = OpenGroupBox(GroupBoxId, ServerPacketHeader.WiredEffectConfigComposer);

        // One context: block 9 with its groups, then the default ints.
        byte[] groups = owns ? [0, 0, 0, 1, 0, 0, 0, OwnGroup, 0, 4, .. "Crew"u8] : [0, 0, 0, 0];
        byte[] defaults = box == "wf_act_remove_group" ? [0, 0, 0, 2, 0, 0, 0, 0, 0, 0, 0, 0] : [0, 0, 0, 1, 0, 0, 0, 0];
        byte[] tail = [0, 0, 0, 1, 0, 0, 0, 9, .. groups, .. defaults];
        Assert.Equal(tail, opened[^tail.Length..]);
    }

    [Fact]
    public void TheMembershipTriggerOpensWithoutAContext()
    {
        GroupHotel();
        PlaceGroupBox(GroupSpeech, "wf_trg_group_membership", 1, 1, 0);

        var opened = OpenGroupBox(GroupSpeech, ServerPacketHeader.WiredTriggeRconfigComposer);

        // No context, then the one default int.
        Assert.Equal(new byte[] { 0, 0, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0 }, opened[^12..]);
    }

    [Fact]
    public async Task InviteToGroupInvitesTheTriggeringUserAndShowsTheInvitation()
    {
        var hotel = GroupHotel();
        await SaveGroupEffect("wf_act_invite_group", OwnGroup);

        Say(hotel.Visitor, "go");

        var invitation = Assert.Single(hotel.VisitorClient.Packets, packet => packet.Header == ServerPacketHeader.GroupInvitationChangedComposer);
        var stored = Assert.Single(hotel.Invitations.Values);
        Assert.Equal((OwnGroup, 8, 0, RoomId), (stored.GroupId, stored.UserId, stored.InviterId, stored.RoomId));
        var reader = new GroupWireReader(invitation.Body);
        Assert.Equal((0, stored.Id, OwnGroup, 1, (int)RoomId), (reader.Int(), reader.Int(), reader.Int(), reader.Int(), reader.Int()));
        Assert.Equal((OwnGroup, "Crew"), (reader.Int(), reader.String()));
    }

    [Fact]
    public async Task InviteToGroupSkipsAMemberAndABoxThatWasNeverSaved()
    {
        var hotel = GroupHotel();
        hotel.Groups[OwnGroup].PublishJoin(8);
        await SaveGroupEffect("wf_act_invite_group", OwnGroup);

        Say(hotel.Visitor, "go");
        hotel.Groups[OwnGroup].DeleteMember(8);
        _room.GetWired().TryRemove(GroupBoxId);
        PlaceGroupBox(GroupBoxId, "wf_act_invite_group", 1, 1, 1);
        Say(hotel.Visitor, "go");

        Assert.DoesNotContain(hotel.VisitorClient.Packets, packet => packet.Header == ServerPacketHeader.GroupInvitationChangedComposer);
        Assert.Empty(hotel.Invitations);
    }

    [Fact]
    public async Task ARoomInvitesTheSameUserTenTimesInSixtySeconds()
    {
        var hotel = GroupHotel();
        await SaveGroupEffect("wf_act_invite_group", OwnGroup);
        _client.Packets.Clear();

        int Tries(int count, int seconds, bool answer = true)
        {
            var shown = hotel.VisitorClient.Packets.Count(packet => packet.Header == ServerPacketHeader.GroupInvitationChangedComposer);

            for (var index = 0; index < count; index++) {
                Say(hotel.Visitor, "go");
                AdvanceGroupClock(seconds);

                if (answer) {
                    hotel.Invitations.Clear();
                }
            }

            return hotel.VisitorClient.Packets.Count(packet => packet.Header == ServerPacketHeader.GroupInvitationChangedComposer) - shown;
        }

        // A try while an invitation is open does not count.
        Assert.Equal(1, Tries(5, 0, answer: false));
        hotel.Invitations.Clear();
        Assert.Equal(9, Tries(9, 4));
        Assert.DoesNotContain(_client.Packets, IsLimitDialog);

        // The refused tries count too: 4 more within the minute, with a dialog and a monitor row at most every 20 seconds.
        Assert.Equal(0, Tries(4, 5));
        Assert.Single(_client.Packets, IsLimitDialog);
        Assert.DoesNotContain(hotel.VisitorClient.Packets, IsLimitDialog);
        Assert.Equal((9, "GROUP_INVITATION_LIMIT", 1), LimitRow());
        Assert.Equal(0, Tries(1, 0));
        Assert.Equal(2, _client.Packets.Count(IsLimitDialog));
        Assert.Equal((9, "GROUP_INVITATION_LIMIT", 2), LimitRow());

        AdvanceGroupClock(60);
        Assert.Equal(1, Tries(1, 0));
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(0, true)]
    public async Task RemoveFromGroupMakesTheMemberLeaveAndCancelsTheInvitationWhenAsked(int cancel, bool invitationKept)
    {
        var hotel = GroupHotel();
        hotel.Groups[OwnGroup].PublishJoin(8);
        hotel.Invitations[(OwnGroup, 8)] = new(1, OwnGroup, 8, 7, RoomId, DateTimeOffset.UnixEpoch);
        await SaveGroupEffect("wf_act_remove_group", OwnGroup, cancel);

        Say(hotel.Visitor, "go");

        Assert.False(hotel.Groups[OwnGroup].IsMember(8));
        Assert.Equal(new object[] { OwnGroup, 8 }, Assert.Single(hotel.Removals));
        Assert.Contains(hotel.VisitorClient.Packets, packet => packet.Header == ServerPacketHeader.GroupDetailsChangedComposer);
        Assert.Equal(invitationKept, hotel.Invitations.ContainsKey((OwnGroup, 8)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARemovedUserGetsThePacketsOfAKick(bool admin)
    {
        var hotel = GroupHotel();
        hotel.Groups[OwnGroup].PublishJoin(8);
        hotel.VisitorStats.FavouriteGroupId = OwnGroup;

        if (admin) {
            hotel.Groups[OwnGroup].MakeAdmin(8);
        }

        await SaveGroupEffect("wf_act_remove_group", OwnGroup, cancel: 0);
        hotel.VisitorClient.Packets.Clear();
        _client.Packets.Clear();

        Say(hotel.Visitor, "go");

        uint[] kick =
        [
            ServerPacketHeader.UpdateFavouriteGroupComposer, ServerPacketHeader.UnknownGroupComposer, ServerPacketHeader.RefreshFavouriteGroupComposer,
            ServerPacketHeader.GroupDetailsChangedComposer
        ];
        Assert.False(hotel.Groups[OwnGroup].IsMember(8));
        Assert.Equal(kick, Headers(hotel.VisitorClient).Intersect(kick));
        Assert.Equal(kick[..1], Headers(_client).Intersect(kick));
    }

    [Fact]
    public async Task RemoveFromGroupNeverRemovesTheOwnerButStillCancelsAnInvitationOfANonMember()
    {
        var hotel = GroupHotel();
        hotel.Invitations[(OwnGroup, 8)] = new(1, OwnGroup, 8, 7, RoomId, DateTimeOffset.UnixEpoch);
        await SaveGroupEffect("wf_act_remove_group", OwnGroup);

        Say(hotel.Owner, "go");
        Say(hotel.Visitor, "go");

        Assert.Empty(hotel.Removals);
        Assert.False(hotel.Invitations.ContainsKey((OwnGroup, 8)));
    }

    [Theory]
    [InlineData("9", 0, true)]
    [InlineData("10", 0, false)]
    [InlineData("9", 1, false)]
    [InlineData("", 0, true)]
    [InlineData("0", 0, false)]
    public async Task TheMembershipTriggerFiresWhenTheUserJoinsTheMatchingGroup(string group, int change, bool fires)
    {
        var hotel = GroupHotel();
        _room.Group = hotel.Groups[OwnGroup];
        await SaveMembershipTrigger(group, change);

        await new JoinGroupEvent(hotel.Participation).Parse(hotel.VisitorClient, ClientPacket(OwnGroup));
        RunGroupCycle();

        Assert.True(hotel.Groups[OwnGroup].IsMember(8));
        Assert.Equal(fires, GroupMessages(hotel.VisitorClient).Contains("changed"));
    }

    [Fact]
    public async Task TwoMatchingTriggersOnOneTileRunTheirStackOnce()
    {
        var hotel = GroupHotel();
        _room.Group = hotel.Groups[OwnGroup];
        await SaveMembershipTrigger("9", 0);
        PlaceGroupBox(WiredLeaveBox, "wf_trg_group_membership", 1, 1, 2);
        Assert.Equal("saved", await SaveGroupBox(WiredLeaveBox, [0], "", users: []));

        await new JoinGroupEvent(hotel.Participation).Parse(hotel.VisitorClient, ClientPacket(OwnGroup));
        RunGroupCycle();

        Assert.Single(GroupMessages(hotel.VisitorClient), "changed");
    }

    [Fact]
    public async Task TheMembershipTriggerFiresOnAnAcceptedRequestAndAnAcceptedInvitation()
    {
        var hotel = GroupHotel(GroupType.Locked);
        await SaveMembershipTrigger("9", 0);

        await new JoinGroupEvent(hotel.Participation).Parse(hotel.VisitorClient, ClientPacket(OwnGroup));
        RunGroupCycle();
        Assert.DoesNotContain("changed", GroupMessages(hotel.VisitorClient));

        await new AcceptGroupMembershipEvent(hotel.Mutation).Parse(_client, ClientPacket(OwnGroup, 8));
        RunGroupCycle();
        Assert.Single(GroupMessages(hotel.VisitorClient), "changed");

        hotel.Groups[OwnGroup].DeleteMember(8);
        hotel.VisitorClient.Packets.Clear();
        hotel.Invitations[(OwnGroup, 8)] = new(1, OwnGroup, 8, 7, RoomId, DateTimeOffset.UnixEpoch);
        await new RespondToGroupInvitationEvent(hotel.InvitationService).Parse(hotel.VisitorClient, ClientPacket(1, 0));
        RunGroupCycle();
        Assert.True(hotel.Groups[OwnGroup].IsMember(8));
        Assert.Single(GroupMessages(hotel.VisitorClient), "changed");
    }

    [Fact]
    public async Task TheMembershipTriggerFiresWhenTheUserLeavesIsKickedOrIsRemovedByWired()
    {
        var hotel = GroupHotel();
        await SaveMembershipTrigger("9", 1);

        hotel.Groups[OwnGroup].PublishJoin(8);
        await new RemoveGroupMemberEvent(hotel.Removal).Parse(hotel.VisitorClient, ClientPacket(OwnGroup, 8));
        RunGroupCycle();
        Assert.Single(GroupMessages(hotel.VisitorClient), "changed");

        hotel.Groups[OwnGroup].PublishJoin(8);
        hotel.VisitorClient.Packets.Clear();
        await new RemoveGroupMemberEvent(hotel.Removal).Parse(_client, ClientPacket(OwnGroup, 8));
        RunGroupCycle();
        Assert.Single(GroupMessages(hotel.VisitorClient), "changed");

        hotel.Groups[OwnGroup].PublishJoin(8);
        hotel.VisitorClient.Packets.Clear();
        PlaceGroupBox(WiredLeaveBox, "wf_act_remove_group", 2, 2, 1);
        AddSpeechBox(WiredLeaveSpeech, "wf_trg_says_something", new() { IntParams = [1, 1, 0], Text = "go" }, 0, 2, 2);
        Assert.Equal("saved", await SaveGroupEffectOn(WiredLeaveBox, "wf_act_remove_group", OwnGroup, 1));
        Say(hotel.Visitor, "go");
        RunGroupCycle();
        Assert.False(hotel.Groups[OwnGroup].IsMember(8));
        Assert.Single(GroupMessages(hotel.VisitorClient), "changed");
    }

    [Fact]
    public async Task TheGroupPacketsOfASayFollowTheLineItself()
    {
        var hotel = GroupHotel();
        hotel.Groups[OwnGroup].PublishJoin(8);
        PlaceGroupBox(WiredLeaveBox, "wf_act_remove_group", 2, 2, 1);
        AddSpeechBox(WiredLeaveSpeech, "wf_trg_says_something", new() { IntParams = [1, 1, 0], Text = "go" }, 0, 2, 2);
        Assert.Equal("saved", await SaveGroupEffectOn(WiredLeaveBox, "wf_act_remove_group", OwnGroup, 1));
        hotel.VisitorClient.Packets.Clear();

        hotel.Visitor.OnChat(0, "go", false);

        var headers = hotel.VisitorClient.Packets.Select(packet => packet.Header).ToList();
        var line = headers.FindIndex(header => header is ServerPacketHeader.ChatComposer or ServerPacketHeader.WhisperComposer);
        Assert.True(line >= 0 && line < headers.IndexOf(ServerPacketHeader.UnknownGroupComposer), string.Join(",", headers));
    }

    // Says Something in mode 2 fires for a whisper too. The group change follows the whisper and does not wait for the next line.
    [Fact]
    public async Task AGroupEffectRunsAfterAWhisper()
    {
        var hotel = GroupHotel();
        hotel.Groups[OwnGroup].PublishJoin(8);
        PlaceGroupBox(WiredLeaveBox, "wf_act_remove_group", 2, 2, 1);
        AddSpeechBox(WiredLeaveSpeech, "wf_trg_says_something", new() { IntParams = [2, 0, 0], Text = "" }, 0, 2, 2);
        Assert.Equal("saved", await SaveGroupEffectOn(WiredLeaveBox, "wf_act_remove_group", OwnGroup, 1));
        hotel.VisitorClient.Packets.Clear();
        _room.MutedUsers = [];
        var chat = new RoomChatService(Quiet<IChatStyleManager>(), Quiet<IChatlogManager>(), new FakeWordFilter(), Quiet<ICommandManager>(),
            Quiet<IModerationManager>(), Quiet<ISettingsManager>(), Quiet<IQuestManager>(), Quiet<IRewardTrackManager>(), Quiet<IGameClientManager>(),
            TimeProvider.System);

        await chat.Whisper(hotel.VisitorClient, "nobody hello", 0);

        Assert.False(hotel.Groups[OwnGroup].IsMember(8));
        var headers = hotel.VisitorClient.Packets.Select(packet => packet.Header).ToList();
        var line = headers.IndexOf(ServerPacketHeader.WhisperComposer);
        Assert.True(line >= 0 && line < headers.IndexOf(ServerPacketHeader.UnknownGroupComposer), string.Join(",", headers));
    }

    [Fact]
    public async Task TheMembershipTriggerRunsWithoutWaitingForARoomTick()
    {
        var hotel = GroupHotel();
        await SaveMembershipTrigger("9", 1);
        hotel.Groups[OwnGroup].PublishJoin(8);

        await new RemoveGroupMemberEvent(hotel.Removal).Parse(hotel.VisitorClient, ClientPacket(OwnGroup, 8));
        WaitForTheMembershipPass();

        Assert.Single(GroupMessages(hotel.VisitorClient), "changed");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(OtherGroup)]
    public async Task JoiningSendsTheMembershipsAndMakesTheFirstGroupTheFavourite(int favourite)
    {
        var hotel = GroupHotel();
        hotel.VisitorStats.FavouriteGroupId = favourite;
        _client.Packets.Clear();

        await new JoinGroupEvent(hotel.Participation).Parse(hotel.VisitorClient, ClientPacket(OwnGroup));

        uint[] shown = favourite == 0 ? [ServerPacketHeader.HabboGroupBadgesComposer, ServerPacketHeader.UpdateFavouriteGroupComposer] : [];
        Assert.Equal([ServerPacketHeader.GroupFurniConfigComposer, ServerPacketHeader.GroupInfoComposer, .. shown, ServerPacketHeader.RefreshFavouriteGroupComposer],
            Headers(hotel.VisitorClient));
        Assert.Equal(shown, Headers(_client));
        Assert.Equal(favourite == 0 ? OwnGroup : favourite, hotel.VisitorStats.FavouriteGroupId);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(0, true)]
    public async Task AJoinInTheHomeRoomSendsAControllerLevelOnlyWhenMembersMayDecorate(int adminOnlyDeco, bool controller)
    {
        var hotel = GroupHotel();
        var group = hotel.Groups[OwnGroup];
        group.RoomId = RoomId;
        group.AdminOnlyDeco = adminOnlyDeco;
        _room.Group = group;

        await new JoinGroupEvent(hotel.Participation).Parse(hotel.VisitorClient, ClientPacket(OwnGroup));

        uint[] level = controller ? [ServerPacketHeader.YouAreControllerComposer] : [];
        Assert.Equal([.. level, ServerPacketHeader.WiredPermissionsComposer, ServerPacketHeader.RaidProtectionCapabilityComposer, ServerPacketHeader.GroupFurniConfigComposer],
            Headers(hotel.VisitorClient).Take(level.Length + 3));
    }

    [Fact]
    public async Task TwoInviteBoxesInOneStackSendOneInvitationAndNothingWhileItIsOpen()
    {
        var hotel = GroupHotel();
        await SaveGroupEffect("wf_act_invite_group", OwnGroup);
        PlaceGroupBox(WiredLeaveBox, "wf_act_invite_group", 1, 1, 2);
        Assert.Equal("saved", await SaveGroupBox(WiredLeaveBox, [OwnGroup]));

        Say(hotel.Visitor, "go");
        Say(hotel.Visitor, "go");
        Assert.Single(hotel.VisitorClient.Packets, packet => packet.Header == ServerPacketHeader.GroupInvitationChangedComposer);

        hotel.Invitations.Clear();
        Say(hotel.Visitor, "go");
        Assert.Equal(2, hotel.VisitorClient.Packets.Count(packet => packet.Header == ServerPacketHeader.GroupInvitationChangedComposer));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AMemberOrAdminWithoutAnOwnGroupHasNoGroupToPick(bool admin)
    {
        var hotel = GroupHotel();
        hotel.Groups.Remove(OwnGroup);
        hotel.Groups[OtherGroup].PublishJoin(7);

        if (admin) {
            hotel.Groups[OtherGroup].MakeAdmin(7);
        }

        PlaceGroupBox(GroupBoxId, "wf_act_invite_group", 1, 1, 1);

        // Block 9 with no groups, then the default ints.
        Assert.Equal(new byte[] { 0, 0, 0, 1, 0, 0, 0, 9, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0 }, OpenGroupBox(GroupBoxId, ServerPacketHeader.WiredEffectConfigComposer)[^20..]);
        Assert.Equal(NotOwned, await SaveGroupBox(GroupBoxId, [OtherGroup]));
    }

    [Theory]
    [InlineData(GroupType.Open)]
    [InlineData(GroupType.Locked)]
    public async Task AMembershipTakesTheOpenInvitationAwayFirst(GroupType type)
    {
        var hotel = GroupHotel(type);
        hotel.Invitations[(OwnGroup, 8)] = new(1, OwnGroup, 8, 0, RoomId, DateTimeOffset.UnixEpoch);

        await new JoinGroupEvent(hotel.Participation).Parse(hotel.VisitorClient, ClientPacket(OwnGroup));

        if (type == GroupType.Locked) {
            hotel.VisitorClient.Packets.Clear();
            await new AcceptGroupMembershipEvent(hotel.Mutation).Parse(_client, ClientPacket(OwnGroup, 8));
        }

        var first = new GroupWireReader(hotel.VisitorClient.Packets[0].Body);
        Assert.Equal(ServerPacketHeader.GroupInvitationChangedComposer, hotel.VisitorClient.Packets[0].Header);
        Assert.Equal((1, 1, OwnGroup, 0), (first.Int(), first.Int(), first.Int(), first.Int()));
    }

    [Theory]
    [InlineData(true, 99, 0, 1)]
    [InlineData(false, 8, 0, 1)]
    [InlineData(true, 8, OwnGroup, 0)]
    public async Task ARoomInvitationNeedsTheUserInAGroupRoom(bool groupRoom, int userId, int groupId, int result)
    {
        var hotel = GroupHotel();
        _room.Group = groupRoom ? hotel.Groups[OwnGroup] : null;
        _client.Packets.Clear();

        await new InviteRoomUserToGroupEvent(hotel.InvitationService).Parse(_client, ClientPacket(userId));

        var sent = new GroupWireReader(Assert.Single(_client.Packets).Body);
        Assert.Equal((groupId, userId, result), (sent.Int(), sent.Int(), sent.Int()));
    }

    [Fact]
    public async Task AcceptingAnInvitationAnswersFirstAndLeavesTheFavouriteAlone()
    {
        var hotel = GroupHotel();
        hotel.Invitations[(OwnGroup, 8)] = new(1, OwnGroup, 8, 0, RoomId, DateTimeOffset.UnixEpoch);

        await new RespondToGroupInvitationEvent(hotel.InvitationService).Parse(hotel.VisitorClient, ClientPacket(1, 0));

        Assert.Equal([ServerPacketHeader.GroupInvitationActionResultComposer, ServerPacketHeader.GroupFurniConfigComposer], Headers(hotel.VisitorClient));
        Assert.Equal(0, hotel.VisitorStats.FavouriteGroupId);
    }

    [Fact]
    public async Task AnApprovedRequestReachesTheNewMemberAndTheRoom()
    {
        var hotel = GroupHotel(GroupType.Locked);
        await new JoinGroupEvent(hotel.Participation).Parse(hotel.VisitorClient, ClientPacket(OwnGroup));
        hotel.VisitorClient.Packets.Clear();
        _client.Packets.Clear();

        await new AcceptGroupMembershipEvent(hotel.Mutation).Parse(_client, ClientPacket(OwnGroup, 8));

        uint[] shown = [ServerPacketHeader.HabboGroupBadgesComposer, ServerPacketHeader.UpdateFavouriteGroupComposer];
        Assert.Equal([.. shown, ServerPacketHeader.GroupFurniConfigComposer], Headers(hotel.VisitorClient));
        Assert.Equal([ServerPacketHeader.GroupMemberUpdatedComposer, .. shown, ServerPacketHeader.RefreshFavouriteGroupComposer], Headers(_client));
        Assert.Equal(OwnGroup, hotel.VisitorStats.FavouriteGroupId);
    }

    [Fact]
    public async Task ANewNameOrDescriptionReloadsTheHomeRoomForEverybody()
    {
        var hotel = GroupHotel();
        _room.ExtraFlood = 2;
        _client.Packets.Clear();
        var service = new GroupAppearanceService(hotel.Manager, new FakeWordFilter(), Proxy<IGroupAppearanceStore>((_, _) => true),
            Proxy<IRoomManager>((_, args) =>
            {
                args[1] = _room;

                return (uint)args[0]! == hotel.Groups[OwnGroup].RoomId;
            }));

        await service.UpdateIdentity(_client, new(OwnGroup, "Crew 2", "new"));

        uint[] reload =
        [
            ServerPacketHeader.RoomInfoUpdatedComposer, ServerPacketHeader.RoomVisualizationSettingsComposer, ServerPacketHeader.RoomChatSettingsComposer, ServerPacketHeader.WiredPermissionsComposer,
            ServerPacketHeader.RaidProtectionCapabilityComposer
        ];
        Assert.Equal(reload, Headers(_client));
        Assert.Equal(reload, Headers(hotel.VisitorClient));
        Assert.Equal(new byte[] { 0, 0, 0, 2 }, _client.Packets[2].Body);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task LeavingAndAKickClearTheFavouriteForTheRoomAndTellBothSides(bool favourite, bool kick)
    {
        var hotel = GroupHotel();
        hotel.Groups[OwnGroup].PublishJoin(8);
        hotel.VisitorStats.FavouriteGroupId = favourite ? OwnGroup : 0;
        _client.Packets.Clear();

        await new RemoveGroupMemberEvent(hotel.Removal).Parse(kick ? _client : hotel.VisitorClient, ClientPacket(OwnGroup, 8));

        uint[] cleared = favourite ? [ServerPacketHeader.UpdateFavouriteGroupComposer] : [];
        uint[] left = [ServerPacketHeader.UnknownGroupComposer, ServerPacketHeader.RefreshFavouriteGroupComposer, ServerPacketHeader.GroupDetailsChangedComposer];
        Assert.Equal([.. cleared, .. left], Headers(hotel.VisitorClient));
        Assert.Equal([.. cleared, .. kick ? left : []], Headers(_client));
        Assert.Equal(0, hotel.VisitorStats.FavouriteGroupId);
    }

    [Fact]
    public async Task AKickOfAUserWhoIsNoMemberAnswersOnlyTheManager()
    {
        var hotel = GroupHotel();
        _client.Packets.Clear();

        await new RemoveGroupMemberEvent(hotel.Removal).Parse(_client, ClientPacket(OwnGroup, 8));

        Assert.Equal([ServerPacketHeader.UnknownGroupComposer, ServerPacketHeader.RefreshFavouriteGroupComposer, ServerPacketHeader.GroupDetailsChangedComposer],
            Headers(_client));
        Assert.Empty(hotel.VisitorClient.Packets);
    }

    [Fact]
    public void AWiredRunLooksUpTheOpenInvitationsOfAllUsersOnce()
    {
        var hotel = GroupHotel();
        hotel.Invitations[(OtherGroup, 8)] = new(1, OtherGroup, 8, 0, RoomId, DateTimeOffset.UnixEpoch);

        Assert.True(hotel.Wired.Invite(OtherGroup, [hotel.Owner, hotel.Visitor], _room));

        Assert.Equal(1, hotel.InvitationStore.Lookups);
        Assert.Equal([7, 8], hotel.Invitations.Keys.Select(key => key.UserId).Order());
    }

    [Fact]
    public void TheInviteLimitForgetsUsersAfterAMinute()
    {
        GroupHotel();
        var wired = _room.GetWired();
        var kept = (System.Collections.IDictionary)typeof(Plus.HabboHotel.Rooms.Instance.WiredComponent)
            .GetField("_groupInvitations", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(wired)!;

        wired.AllowGroupInvitation(1);
        AdvanceGroupClock(30);
        wired.AllowGroupInvitation(2);
        AdvanceGroupClock(30);
        wired.AllowGroupInvitation(3);

        Assert.Equal([2, 3], kept.Keys.Cast<int>().Order());
    }

    private static uint[] Headers(TestClient client) => [.. client.Packets.Select(packet => packet.Header)];

    // A box of the room owner.
    private void PlaceGroupBox(uint id, string name, int x, int y, double height)
    {
        PlaceSavedBox(id, name, x, y, height);
        GetBox(id).Item.UserId = 7;
    }

    private void AdvanceGroupClock(int seconds) => _groupClock!.Now = _groupClock.Now.AddSeconds(seconds);

    private static bool IsLimitDialog((uint Header, byte[] Body) packet) => packet.Header == ServerPacketHeader.RoomNotificationComposer
        && Encoding.UTF8.GetString(packet.Body).Contains("${room.error.wired.group_invitation_limit}", StringComparison.Ordinal);

    private (int, string, int) LimitRow()
    {
        var row = Assert.Single(_room.GetWired().ReadErrors(), row => row.ErrorId == 9);

        return (row.ErrorId, row.ErrorName, row.ThrowCount);
    }

    // A membership change starts a pass of its own.
    private void WaitForTheMembershipPass() =>
        Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref _room.CycleSlot) == 0, TimeSpan.FromSeconds(10)));

    private void RunGroupCycle()
    {
        WaitForTheMembershipPass();
        _room.GetWired().OnFastCycle();
        _room.GetWired().OnCycle();
    }

    private void Say(RoomUser user, string text)
    {
        user.OnChat(0, text, false);
        RunGroupCycle();
    }

    private static string[] GroupMessages(TestClient client) =>
        [.. ChatTexts(client, ServerPacketHeader.ChatComposer), .. ChatTexts(client, ServerPacketHeader.WhisperComposer)];

    private async Task<string> SaveGroupEffect(string box, int groupId, int cancel = 1)
    {
        PlaceGroupBox(GroupBoxId, box, 1, 1, 1);
        AddSpeechBox(GroupSpeech, "wf_trg_says_something", new() { IntParams = [1, 1, 0], Text = "go" }, 0);

        return await SaveGroupEffectOn(GroupBoxId, box, groupId, cancel);
    }

    private Task<string> SaveGroupEffectOn(uint id, string box, int groupId, int cancel) =>
        SaveGroupBox(id, box == "wf_act_remove_group" ? [groupId, cancel] : [groupId]);

    private Task<string> SaveMembershipTrigger(string group, int change)
    {
        PlaceGroupBox(GroupSpeech, "wf_trg_group_membership", 1, 1, 0);
        AddSpeechBox(GroupMessage, "wf_act_show_message", new() { IntParams = [0, 1, 34, -1], Text = "changed" }, 1);

        return SaveGroupBox(GroupSpeech, [change], group, users: []);
    }

    // The raw save of a group box: UpdateAction with its delay, UpdateTrigger without one.
    private async Task<string> SaveGroupBox(uint id, int[] ints, string text = "", int delay = 0, int[]? furni = null, int[]? users = null, string[]? variables = null,
        int[]? picks = null)
    {
        picks ??= [];
        furni ??= [];
        users ??= [0];
        variables ??= [];
        var trigger = ((IWiredConfiguredItem)GetBox(id)).Descriptor.Category == WiredBoxCategory.Trigger;
        object[] body = [(int)id, ints.Length, .. ints, text, picks.Length, .. picks, .. trigger ? Array.Empty<object>() : [delay], furni.Length, .. furni, users.Length, .. users,
            variables.Length, .. variables, 0];
        _client.Packets.Clear();
        IPacketEvent save = trigger ? new SaveWiredTriggerConfigEvent(GroupSaveService()) : new SaveWiredEffectConfigEvent(GroupSaveService());
        await save.Parse(_client, ClientPacket(body));

        return SaveAnswer();
    }

    private WiredNativeEditorConfiguration StoredGroupBox(uint id) => ((IWiredConfiguredItem)GetBox(id)).Configuration.Origin!.Native;

    private byte[] OpenGroupBox(uint id, uint header)
    {
        _client.Packets.Clear();
        new InteractorWired().OnTrigger(_client, GetBox(id).Item, 0, true);

        return Assert.Single(_client.Packets, packet => packet.Header == header).Body;
    }

    private static WiredConfigurationService GroupSaveService() =>
        new(TestWiredConfigurationStore.Instance, null!, new FakeWordFilter(), TestLogging.For<WiredConfigurationService>(), new EverySaveInItsOwnSlot());

    private Plus.HabboHotel.Items.Wired.IWiredItem GetBox(uint id)
    {
        Assert.True(_room.GetWired().TryGet(id, out var box));

        return box!;
    }

    private GroupWiredHotel GroupHotel(GroupType type = GroupType.Open)
    {
        var (_, owner, visitor, visitorClient, clock) = PrepareTwoUsers();
        _groupClock = clock;
        visitorClient.GetHabbo().HabboStats = new HabboStats(0, 0, 0, 0, 0, 0, 0, 0, 0, "");
        visitorClient.Packets.Clear();
        var hotel = new GroupWiredHotel(owner, visitor, visitorClient, _client, type);
        _room.GetWired().GroupMembership = hotel.Wired;

        return hotel;
    }

    private sealed class GroupWiredHotel
    {
        public GroupWiredHotel(RoomUser owner, RoomUser visitor, TestClient visitorClient, TestClient ownerClient, GroupType type)
        {
            Owner = owner;
            Visitor = visitor;
            VisitorClient = visitorClient;
            Groups[OwnGroup] = NewGroup(OwnGroup, 7, type);
            Groups[OtherGroup] = NewGroup(OtherGroup, 5, GroupType.Open);
            var clients = Proxy<IGameClientManager>((method, args) => method switch
            {
                "GetClientByUserId" => (int)args[0]! switch { 7 => ownerClient, 8 => visitorClient, _ => null },
                "get_GetClients" => new List<GameClient> { ownerClient, visitorClient },
                _ => throw new NotSupportedException(method)
            });
            var manager = Proxy<IGroupManager>((method, args) =>
            {
                switch (method) {
                    case "TryGetGroup":
                        var found = Groups.TryGetValue((int)args[0]!, out var group);
                        args[1] = group;

                        return found;
                    case "GetGroupsForUser":
                        return Groups.Values.Where(member => member.CreatorId == (int)args[0]! || member.IsMember((int)args[0]!)).ToList();
                    case "GetColourCode":
                        return "";
                    default:
                        throw new NotSupportedException(method);
                }
            });
            Manager = manager;
            var snapshots = Proxy<IGroupInfoSnapshotService>((_, args) =>
            {
                var group = (Group)args[0]!;

                return new GroupInfoSnapshot(group.Id, group.Type, group.Name, group.Description, group.Badge, group.RoomId, "HQ",
                    group.MemberCount, "1-1-2023", "Owner", false, false, false, false, group.RequestCount, false, group.ForumEnabled);
            });
            var rooms = Proxy<IRoomManager>((method, args) =>
            {
                args[1] = null;

                return false;
            });
            var events = new GroupMembershipEvents(clients);
            var store = InvitationStore = new GroupWiredInvitationStore(Invitations);
            var gate = new AccountSessionGate();
            Participation = new GroupParticipationService(manager, snapshots, clients, new GroupWiredJoinStore(Invitations), gate, new TestGroupLimits(), store, events);
            Mutation = new GroupMembershipMutationService(manager, rooms,
                Proxy<IGroupMemberIdentityLookup>((_, args) => new GroupMemberIdentity((int)args[0]!, "guest", "hr-1")),
                Proxy<IGroupMembershipMutationStore>((method, _) => method == nameof(IGroupMembershipMutationStore.JoinedAt) ? null : GroupJoinOutcome.Inserted), clients, Participation, new TestGroupLimits(),
                new GroupInvitationService(store, Participation, manager, clients, new TestGroupLimits(), TimeProvider.System));
            Removal = new GroupRemovalService(manager, rooms, Proxy<ISettingsManager>((_, _) => "0"), clients,
                Proxy<IGroupRemovalStore>((method, args) =>
                {
                    if (method == nameof(IGroupRemovalStore.RemoveMember)) {
                        Removals.Add(new object[] { args[0]!, args[1]! });
                    }

                    return true;
                }), gate, events);
            InvitationService = new GroupInvitationService(store, Participation, manager, clients, new TestGroupLimits(), TimeProvider.System);
            Wired = new WiredGroupMembership(manager, InvitationService, Removal);
        }

        public GroupWiredInvitationStore InvitationStore { get; }
        public IGroupManager Manager { get; }
        public RoomUser Owner { get; }
        public RoomUser Visitor { get; }
        public TestClient VisitorClient { get; }
        public HabboStats VisitorStats => VisitorClient.GetHabbo().HabboStats!;
        public Dictionary<int, Group> Groups { get; } = new();
        public Dictionary<(int GroupId, int UserId), GroupInvitation> Invitations { get; } = new();
        public List<object[]> Removals { get; } = new();
        public GroupParticipationService Participation { get; }
        public GroupMembershipMutationService Mutation { get; }
        public GroupRemovalService Removal { get; }
        public GroupInvitationService InvitationService { get; }
        public WiredGroupMembership Wired { get; }

        private static Group NewGroup(int id, int owner, GroupType type) => new(id, id == OwnGroup ? "Crew" : "Others", "desc",
            "b01014s02024", 1, owner, DateTimeOffset.FromUnixTimeSeconds(1_700_000_000), (int)type, 3, 4, 0, false, GroupMembershipSnapshot.Empty);
    }

    private sealed class GroupWiredJoinStore(Dictionary<(int GroupId, int UserId), GroupInvitation> invitations) : IGroupParticipationStore
    {
        public int CountMemberships(int userId) => throw new NotSupportedException();

        public GroupJoinOutcome Join(int userId, int groupId, bool request, int membershipLimit)
        {
            if (!request) {
                invitations.Remove((groupId, userId));
            }

            return GroupJoinOutcome.Inserted;
        }

        public bool SaveFavourite(int userId, int groupId) => true;
    }

    private sealed class GroupWiredInvitationStore(Dictionary<(int GroupId, int UserId), GroupInvitation> rows) : IGroupInvitationStore
    {
        public int? Save(int groupId, int userId, int inviterId, uint roomId, DateTimeOffset createdAt)
        {
            var id = rows.Count + 1;

            return rows.TryAdd((groupId, userId), new(id, groupId, userId, inviterId, roomId, createdAt)) ? id : null;
        }

        public GroupInvitation? Find(int invitationId) => rows.Values.FirstOrDefault(invitation => invitation.Id == invitationId);

        public GroupInvitation? Find(int groupId, int userId) => rows.GetValueOrDefault((groupId, userId));

        public int Lookups { get; private set; }

        public IReadOnlySet<int> Invited(int groupId, IReadOnlyCollection<int> userIds)
        {
            Lookups++;

            return userIds.Where(userId => rows.ContainsKey((groupId, userId))).ToHashSet();
        }

        public IReadOnlyList<GroupInvitation> ForGroup(int groupId) => throw new NotSupportedException();

        public bool Delete(int invitationId) => Find(invitationId) is { } invitation && rows.Remove((invitation.GroupId, invitation.UserId));

        public void DeleteAll(int userId) => throw new NotSupportedException();

        public int Count(int userId) => rows.Values.Count(invitation => invitation.UserId == userId);

        public GroupInvitee Invitee(int userId, int inviterId) => new(true, false, false, 2, 0);

        public int Mode(int userId) => throw new NotSupportedException();

        public bool SaveMode(int userId, int mode) => throw new NotSupportedException();

        public GroupJoinOutcome Accept(int userId, int groupId, int membershipLimit) =>
            rows.Remove((groupId, userId)) ? GroupJoinOutcome.Inserted : GroupJoinOutcome.Refused;
    }

    private sealed class GroupWireReader(byte[] body)
    {
        private int _at;

        public int Int()
        {
            var value = BinaryPrimitives.ReadInt32BigEndian(body.AsSpan(_at, 4));
            _at += 4;

            return value;
        }

        public string String()
        {
            var length = BinaryPrimitives.ReadUInt16BigEndian(body.AsSpan(_at, 2));
            var value = Encoding.UTF8.GetString(body, _at + 2, length);
            _at += 2 + length;

            return value;
        }
    }
}
