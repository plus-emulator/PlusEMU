using Plus.Communication.Flash;
using Plus.Communication.Packets.Incoming.Rooms.Furni.Wired;
using Plus.Communication.Packets.Outgoing;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.Wired;
using Plus.HabboHotel.Items.Wired.Cinematic;
using Plus.HabboHotel.Items.Wired.Configuration;
using Plus.HabboHotel.Items.Wired.Variables;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.Instance;
using Plus.HabboHotel.Users.Effects;
using Xunit;

namespace Plus.Tests;

// The cinematic boxes send camera operations to their affected users, the user effect boxes and conditions work on the avatar
// effect, Play Trax Sound sends a sample id and Set Speech Visibility limits who sees the triggering speech.
public partial class PlacedFurniRoomTests
{
    private const uint CineSay = 1100, CineBox = 1110, CineFurni = 1130, CineFurni2 = 1131, CinePad = 1132, CineText = 1140;

    [Fact]
    public async Task ControlCameraSendsItsSavedFlagsOnlyToTheAffectedUser()
    {
        var (wired, owner, visitor, visitorClient, _) = CinematicRoom();
        await CineStack(0, "go", ("wf_act_cine_control_camera", [1, 0, 1, 300, 500, 0, 1, 1, 0, 0]));

        Say(visitor, "go");

        Assert.Equal(["76 1,0,1,300,500,0,1,1,0,0"], CinematicOps(visitorClient));
        Assert.Empty(CinematicOps(_client));
        Assert.True(wired.IsCameraControlled(visitor));
        Assert.False(wired.IsCameraControlled(owner));
    }

    [Fact]
    public async Task StopCameraReleasesTheControl()
    {
        var (wired, _, visitor, visitorClient, _) = CinematicRoom();
        await CineStack(0, "go", ("wf_act_cine_control_camera", [0, 0, 0, 200, 800, 0, 0, 0, 0, 0]));
        await CineStack(1, "stop", ("wf_act_cine_stop_camera", [400, 1]));
        Say(visitor, "go");
        visitorClient.Packets.Clear();

        Say(visitor, "stop");

        Assert.Equal(["70 400,1"], CinematicOps(visitorClient));
        Assert.False(wired.IsCameraControlled(visitor));
    }

    [Fact]
    public async Task CameraOnlyOperationsNeedTheCameraControl()
    {
        var (_, _, visitor, visitorClient, _) = CinematicRoom();
        await CineStack(0, "shake", ("wf_act_cine_camera_shake", [1000, 8]), ("wf_act_cine_zoom_camera", [300, 400]));
        await CineStack(1, "go", ("wf_act_cine_control_camera", [0, 0, 0, 200, 800, 0, 0, 0, 0, 0]));

        Say(visitor, "shake");
        Assert.Empty(CinematicOps(visitorClient));

        Say(visitor, "go");
        visitorClient.Packets.Clear();
        Say(visitor, "shake");
        Assert.Equal(["71 1000,8", "74 300,400"], CinematicOps(visitorClient).Order());
    }

    [Fact]
    public async Task CameraFxWorksWithoutControlExceptDizzyBlindAndBlur()
    {
        var (_, _, visitor, visitorClient, _) = CinematicRoom();
        await CineStack(0, "fx", ("wf_act_cine_camera_fx", [0, 1000, 50, 0]), ("wf_act_cine_camera_fx", [2, 0, 60, 0]),
            ("wf_act_cine_camera_fx", [3, 1000, 70, 0]), ("wf_act_cine_camera_fx", [9, 0, 80, 0]), ("wf_act_cine_camera_fx", [5, 2000, 90, 1]));

        Say(visitor, "fx");

        Assert.Equal(["75 0,1000,50,0", "75 5,2000,90,1"], CinematicOps(visitorClient).Order());
    }

    [Fact]
    public async Task MoveCameraSendsThePositionAndIdOfTheTargetFurni()
    {
        var (_, _, visitor, visitorClient, _) = CinematicRoom();
        await CineStack(0, "go", ("wf_act_cine_control_camera", [0, 0, 0, 200, 800, 0, 0, 0, 0, 0]));
        await CineStack(1, "move", ("wf_act_cine_move_camera", [800, 3, 0], [CineFurni]));
        Say(visitor, "go");
        visitorClient.Packets.Clear();

        Say(visitor, "move");

        Assert.Equal(["72 800,3,2000,1000,0,10,1130"], CinematicOps(visitorClient));
    }

    [Fact]
    public async Task MoveCameraAndFollowSendTheTargetUserAsItsRoomIndex()
    {
        var (_, _, visitor, visitorClient, _) = CinematicRoom();
        await CineStack(0, "go", ("wf_act_cine_control_camera", [0, 0, 0, 200, 800, 0, 0, 0, 0, 0]));
        await CineStack(1, "move", ("wf_act_cine_move_camera", [500, 1, 1], []), ("wf_act_cine_follow_object", [1], []));
        Say(visitor, "go");
        visitorClient.Packets.Clear();

        Say(visitor, "move");

        // Effects of one stack run in a random order.
        Assert.Equal([$"72 500,1,1000,3000,0,100,{visitor.VirtualId}", $"73 100,{visitor.VirtualId}"], CinematicOps(visitorClient).Order());
    }

    [Fact]
    public async Task FollowObjectSendsTheTargetFurni()
    {
        var (_, _, visitor, visitorClient, _) = CinematicRoom();
        await CineStack(0, "go", ("wf_act_cine_control_camera", [0, 0, 0, 200, 800, 0, 0, 0, 0, 0]));
        await CineStack(1, "follow", ("wf_act_cine_follow_object", [0], [CineFurni]));
        Say(visitor, "go");
        visitorClient.Packets.Clear();

        Say(visitor, "follow");

        Assert.Equal(["73 10,1130"], CinematicOps(visitorClient));
    }

    [Fact]
    public async Task DarknessWorksWithoutControlAndDarkensTheWholeScreenWithoutATarget()
    {
        var (_, _, visitor, visitorClient, _) = CinematicRoom();
        await CineStack(0, "dark", ("wf_act_cine_darkness", [0, 0, 60, -10, 0, 4, -10, 1, 2, 1, 0]));

        Say(visitor, "dark");

        Assert.Equal(["79 0,60,4,1,2,1,0,-1"], CinematicOps(visitorClient));
    }

    [Fact]
    public async Task DarknessSendsItsSpotlightTarget()
    {
        var (_, _, visitor, visitorClient, _) = CinematicRoom();
        await CineStack(0, "dark", ("wf_act_cine_darkness", [0, 0, 80, -10, 0, 3, -10, 3, 0, 0, 1]),
            ("wf_act_cine_darkness", [1, 0, 80, -10, 0, 3, -10, 0, 0, 1, 0]));

        Say(visitor, "dark");

        // Effects of one stack run in a random order.
        Assert.Equal([$"79 0,80,3,3,0,0,100,{visitor.VirtualId}", "79 1,80,3,0,0,1,0,-1"], CinematicOps(visitorClient).Order());
    }

    [Fact]
    public async Task SpeechNeedsControlAndNumbersEachSpeech()
    {
        var (_, _, visitor, visitorClient, _) = CinematicRoom();
        await CineStack(0, "go", ("wf_act_cine_control_camera", [0, 0, 0, 200, 800, 0, 0, 0, 0, 0]));
        await CineStack(1, "talk", ("wf_act_cine_speech", [1, 1, 4000, 1, 0, 1000, 0, 0, 0, -10, 0, 0], "Hello"));
        await CineStack(2, "card", ("wf_act_cine_speech", [0, 0, 4000, 0, 1, 1500, 0, 0, 0, -10, 1, 0], "Look", [CineFurni]));

        Say(visitor, "talk");
        Assert.Empty(CinematicOps(visitorClient));

        Say(visitor, "go");
        visitorClient.Packets.Clear();
        Say(visitor, "talk");
        Say(visitor, "card");

        Assert.Equal([$"80 100,{visitor.VirtualId},4000,1,-1,1,0 'Hello'", "80 10,1130,0,0,1500,2,1 'Look'"], CinematicOps(visitorClient));
    }

    [Fact]
    public async Task CloseSpeechClosesTheCardOfItsSpeaker()
    {
        var (_, _, visitor, visitorClient, _) = CinematicRoom();
        await CineStack(0, "go", ("wf_act_cine_control_camera", [0, 0, 0, 200, 800, 0, 0, 0, 0, 0]));
        await CineStack(1, "close", ("wf_act_cine_close_speech", [0], [CineFurni]));
        Say(visitor, "go");
        visitorClient.Packets.Clear();

        Say(visitor, "close");

        Assert.Equal(["86 10,1130"], CinematicOps(visitorClient));
    }

    [Fact]
    public async Task ACompletedSpeechIsAcceptedOnlyFromItsViewer()
    {
        var (wired, _, visitor, visitorClient, _) = CinematicRoom();
        await CineStack(0, "go", ("wf_act_cine_control_camera", [0, 0, 0, 200, 800, 0, 0, 0, 0, 0]));
        await CineStack(1, "talk", ("wf_act_cine_speech", [1, 1, 4000, 1, 0, 1000, 0, 0, 0, -10, 0, 0], "Hello"));
        Say(visitor, "go");
        Say(visitor, "talk");

        Assert.Equal(1, wired.OpenCinematicSpeeches(visitor));
        await new CompleteCinematicSpeechEvent().Parse(_client, ClientPacket((int)RoomId, 1, 0));
        Assert.Equal(1, wired.OpenCinematicSpeeches(visitor));
        await new CompleteCinematicSpeechEvent().Parse(visitorClient, ClientPacket((int)RoomId, 1, 0));
        Assert.Equal(0, wired.OpenCinematicSpeeches(visitor));
    }

    [Fact]
    public async Task SkipReleasesTheCameraAndFiresTheSkipTrigger()
    {
        var (wired, _, visitor, visitorClient, _) = CinematicRoom();
        await CineStack(0, "go", ("wf_act_cine_control_camera", [0, 0, 0, 200, 800, 0, 1, 0, 0, 0]));
        await SkipStack(1);
        Say(visitor, "go");
        visitorClient.Packets.Clear();

        await new SkipCinematicCameraEvent().Parse(visitorClient, ClientPacket());
        RunGroupCycle();

        Assert.Equal(["70 800,0"], CinematicOps(visitorClient));
        Assert.Contains("SKIPPED", GroupMessages(visitorClient));
        Assert.False(wired.IsCameraControlled(visitor));
    }

    [Fact]
    public async Task SkipIsRefusedWhenTheBoxDoesNotAllowItAndTheUserCannotEditWired()
    {
        var (wired, _, visitor, visitorClient, _) = CinematicRoom();
        await CineStack(0, "go", ("wf_act_cine_control_camera", [0, 0, 0, 200, 800, 0, 0, 0, 0, 0]));
        await SkipStack(1);
        Say(visitor, "go");
        visitorClient.Packets.Clear();

        await new SkipCinematicCameraEvent().Parse(visitorClient, ClientPacket());
        RunGroupCycle();

        Assert.Empty(CinematicOps(visitorClient));
        Assert.DoesNotContain("SKIPPED", GroupMessages(visitorClient));
        Assert.True(wired.IsCameraControlled(visitor));
    }

    [Fact]
    public async Task AUserWhoCanEditWiredMaySkipAnyControl()
    {
        var (wired, owner, _, _, _) = CinematicRoom();
        await CineStack(0, "go", ("wf_act_cine_control_camera", [0, 0, 0, 200, 800, 0, 0, 0, 0, 0]));
        await SkipStack(1);
        Say(owner, "go");
        _client.Packets.Clear();

        await new SkipCinematicCameraEvent().Parse(_client, ClientPacket());
        RunGroupCycle();

        Assert.Equal(["70 800,0"], CinematicOps(_client));
        Assert.Contains("SKIPPED", GroupMessages(_client));
        Assert.False(wired.IsCameraControlled(owner));
    }

    [Fact]
    public async Task SkipWithoutControlDoesNothing()
    {
        var (_, _, _, visitorClient, _) = CinematicRoom();
        await SkipStack(1);

        await new SkipCinematicCameraEvent().Parse(visitorClient, ClientPacket());
        RunGroupCycle();

        Assert.Empty(CinematicOps(visitorClient));
        Assert.DoesNotContain("SKIPPED", GroupMessages(visitorClient));
    }

    [Fact]
    public async Task TheCameraConditionsReadTheControlOfTheUser()
    {
        var (_, _, visitor, visitorClient, _) = CinematicRoom();
        await CineStack(0, "go", ("wf_act_cine_control_camera", [0, 0, 0, 200, 800, 0, 0, 0, 0, 0]));
        await ConditionStack(1, "check", "wf_cnd_cine_camera_controlled", [], [], "CONTROLLED");
        await ConditionStack(2, "check", "wf_cnd_cine_no_camera_control", [], [], "FREE");

        Say(visitor, "check");
        Assert.Equal(["FREE"], CineMessages(visitorClient));

        Say(visitor, "go");
        visitorClient.Packets.Clear();
        Say(visitor, "check");
        Assert.Equal(["CONTROLLED"], CineMessages(visitorClient));
    }

    [Fact]
    public async Task LeavingTheRoomEndsTheControl()
    {
        var (wired, _, visitor, visitorClient, _) = CinematicRoom();
        await CineStack(0, "go", ("wf_act_cine_control_camera", [0, 0, 0, 200, 800, 0, 0, 0, 0, 0]));
        Say(visitor, "go");

        _room.GetRoomUserManager().RemoveUserFromRoom(visitorClient, true, false);

        Assert.False(wired.IsCameraControlled(visitor));
    }

    [Fact]
    public async Task UserWalksToFurniOnlyWhileTheCameraIsControlled()
    {
        var (_, _, visitor, _, _) = CinematicRoom();
        await CineStack(0, "go", ("wf_act_cine_control_camera", [0, 0, 0, 200, 800, 0, 0, 0, 0, 0]));
        await CineStack(1, "walk", ("wf_act_user_walk_to_furni", [], [CinePad]));

        Say(visitor, "walk");
        Assert.Null(visitor.Movement.Commands.Read());

        Say(visitor, "go");
        Say(visitor, "walk");
        var walk = Assert.IsType<Plus.HabboHotel.Rooms.PathFinding.MoveCommand>(visitor.Movement.Commands.Read());
        Assert.Equal((3, 3), (walk.X, walk.Y));
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    [InlineData(100, 2)]
    public async Task MoveFurniTowardsStepsToTheUserAndStopsBesideIt(int tiles, int x)
    {
        var (_, _, visitor, _, _) = CinematicRoom();
        var mover = _room.GetRoomItemHandler().GetItem(CineFurni2)!;
        Stand(visitor, 3, 2);
        await CineStack(0, "move", ("wf_act_move_furni_towards", [1, tiles], [CineFurni2]));

        Say(visitor, "move");

        Assert.Equal((x, 2), (mover.GetX, mover.GetY));
    }

    [Fact]
    public async Task GiveUserEffectGivesTheChosenEffectOrTheEffectOfTheFxFurni()
    {
        var (_, _, visitor, _, _) = CinematicRoom();
        var fx = Furni(1133, InteractionType.Effect, WiredBoxType.None);
        fx.Definition.EffectId = 12;
        Assert.True(_room.GetRoomItemHandler().SetFloorItem(null!, fx, 1, 1, 0, true, false, false));
        await CineStack(0, "give", ("wf_act_give_user_effect", [WiredCinematicRules.OfferedEffects[1], 0]));
        await CineStack(1, "furni", ("wf_act_give_user_effect", [0, 1], [1133u]));
        await CineStack(2, "none", ("wf_act_give_user_effect", [0, 0]));

        Say(visitor, "give");
        Assert.Equal(WiredCinematicRules.OfferedEffects[1], visitor.CurrentEffect);
        Say(visitor, "furni");
        Assert.Equal(12, visitor.CurrentEffect);
        Say(visitor, "none");
        Assert.Equal(0, visitor.CurrentEffect);
    }

    [Fact]
    public async Task TheSandboxBoxGivesAnyEffectId()
    {
        var (_, _, visitor, _, _) = CinematicRoom();
        await CineStack(0, "give", ("wf_act_give_user_effect_sandbox", [4242]));

        Say(visitor, "give");

        Assert.Equal(4242, visitor.CurrentEffect);
    }

    [Fact]
    public async Task TheEffectConditionsCompareTheCurrentEffect()
    {
        var (_, _, visitor, visitorClient, _) = CinematicRoom();
        var effect = WiredCinematicRules.OfferedEffects[1];
        await ConditionStack(1, "check", "wf_cnd_user_has_effect", [effect, 0], [], "HAS");
        await ConditionStack(2, "check", "wf_cnd_not_user_has_effect", [effect, 0], [], "LACKS");

        Say(visitor, "check");
        Assert.Equal(["LACKS"], CineMessages(visitorClient));

        visitor.ApplyEffect(effect);
        visitorClient.Packets.Clear();
        Say(visitor, "check");
        Assert.Equal(["HAS"], CineMessages(visitorClient));
    }

    [Fact]
    public async Task PlayTraxSoundNeedsItsPackInTheRoomToSave()
    {
        CinematicRoom();
        PlaceSavedBox(CineBox, "wf_act_play_trax_sound", 0, 0, 1);

        Assert.Equal(WiredCinematicRules.TraxPackNotInRoom, await SaveCine(CineBox, "wf_act_play_trax_sound", [80, 0, 1, -10, 0, 0]));
        Assert.Equal("saved", await SaveCine(CineBox, "wf_act_play_trax_sound", [80, 0, 1, -10, 1, 0]));

        PlaceTraxPack(1134, 80, 3, 2);
        Assert.Equal("saved", await SaveCine(CineBox, "wf_act_play_trax_sound", [80, 0, 1, -10, 0, 0]));
    }

    [Fact]
    public async Task PlayTraxSoundSendsTheSampleToEveryoneOrToTheChosenUsers()
    {
        var (_, _, visitor, visitorClient, _) = CinematicRoom();
        PlaceTraxPack(1134, 80, 3, 2);
        PlaceTraxPack(1135, 81, 0, 1);
        await CineStack(0, "all", ("wf_act_play_trax_sound", [80, 0, 3, -10, 0, 0]));
        await CineStack(1, "me", ("wf_act_play_trax_sound", [80, 0, 9, -10, 0, 1]));
        await CineStack(2, "furni", ("wf_act_play_trax_sound", [80, 0, 2, -10, 1, 0], [1135u]));

        Say(visitor, "all");
        Assert.Equal(["42 739"], TraxSamples(visitorClient));
        Assert.Equal(["42 739"], TraxSamples(_client));

        ClearPackets(visitorClient);
        Say(visitor, "me");
        Assert.Equal(["42 745"], TraxSamples(visitorClient));
        Assert.Empty(TraxSamples(_client));

        ClearPackets(visitorClient);
        Say(visitor, "furni");
        Assert.Equal(["42 747"], TraxSamples(visitorClient));
    }

    [Fact]
    public async Task SetSpeechVisibilityShowsTheSpeechOnlyToTheChosenUsersWithTheIndicator()
    {
        var (_, _, visitor, visitorClient, _) = CinematicRoom();
        await CineStack(0, "secret", ("wf_act_set_speech_visibility", [3]));

        Say(visitor, "secret");

        Assert.Empty(ChatTexts(_client, ServerPacketHeader.ChatComposer));
        var chat = Assert.Single(visitorClient.Packets, packet => packet.Header == ServerPacketHeader.ChatComposer);
        Assert.Equal(("secret", 3), ChatIndicator(chat.Body));
    }

    [Fact]
    public void NormalChatHasNoIndicator()
    {
        var (_, _, visitor, visitorClient, _) = CinematicRoom();

        Say(visitor, "hello");

        var chat = Assert.Single(visitorClient.Packets, packet => packet.Header == ServerPacketHeader.ChatComposer);
        Assert.Equal(("hello", null), ChatIndicator(chat.Body));
    }

    [Fact]
    public async Task TheSpeechVisibilityEditorTellsWhetherAKeywordTriggerIsInTheStack()
    {
        CinematicRoom();
        await CineStack(0, "secret", ("wf_act_set_speech_visibility", [3]));
        PlaceSavedBox(CineBox + 9, "wf_act_set_speech_visibility", 3, 0, 1);

        Assert.Equal(Ints(1, 12).Append((byte)1), await EditorTail(CineBox, "wf_act_set_speech_visibility", 9));
        Assert.Equal(Ints(1, 12).Append((byte)0), await EditorTail(CineBox + 9, "wf_act_set_speech_visibility", 9));
    }

    [Theory]
    [InlineData("wf_act_give_user_effect")]
    [InlineData("wf_cnd_user_has_effect")]
    [InlineData("wf_cnd_not_user_has_effect")]
    public async Task TheEffectEditorsListTheOfferedEffects(string name)
    {
        CinematicRoom();
        PlaceSavedBox(CineBox, name, 0, 0, 1);
        int[] expected = [1, 13, WiredCinematicRules.OfferedEffects.Length, .. WiredCinematicRules.OfferedEffects];

        Assert.Equal(Ints(expected), await EditorTail(CineBox, name, expected.Length * 4));
    }

    // Owner and visitor in the room: the visitor stands on (1, 3), the owner on (3, 1), a plain furni on (2, 1), a second one on (0, 2)
    // and a walkable pad on (3, 3). The boxes stand on the first row.
    private (WiredComponent Wired, RoomUser Owner, RoomUser Visitor, TestClient VisitorClient, SpeechClock Clock) CinematicRoom()
    {
        var prepared = PrepareTwoUsers();
        var effects = new EffectsComponent(TimeProvider.System);
        prepared.VisitorClient.GetHabbo().Effects = effects;
        effects.Init(prepared.VisitorClient.GetHabbo());
        Stand(prepared.Visitor, 1, 3);
        Stand(prepared.Owner, 3, 1);
        Assert.True(_room.GetRoomItemHandler().SetFloorItem(null!, Furni(CineFurni, InteractionType.None, WiredBoxType.None), 2, 1, 0, true, false, false));
        Assert.True(_room.GetRoomItemHandler().SetFloorItem(null!, Furni(CineFurni2, InteractionType.None, WiredBoxType.None), 0, 2, 0, true, false, false));
        var pad = Furni(CinePad, InteractionType.None, WiredBoxType.None);
        pad.Definition.Walkable = true;
        pad.Definition.Height = 0;
        Assert.True(_room.GetRoomItemHandler().SetFloorItem(null!, pad, 3, 3, 0, true, false, false));
        ClearPackets(prepared.VisitorClient);

        return prepared;
    }

    private void PlaceTraxPack(uint id, int pack, int x, int y)
    {
        var item = Furni(id, InteractionType.None, WiredBoxType.None);
        item.Definition.ItemName = "sound_set_" + pack;
        Assert.True(_room.GetRoomItemHandler().SetFloorItem(null!, item, x, y, 0, true, false, false));
    }

    // A Says Keyword trigger on (x, 0) that does not hide the speech, with the boxes stacked above it in order.
    private async Task CineStack(int x, string word, params (string Name, int[] Ints, uint[] Picks)[] boxes) =>
        await CineStack(x, word, boxes.Select(box => (box.Name, box.Ints, "", box.Picks)).ToArray());

    private async Task CineStack(int x, string word, params (string Name, int[] Ints)[] boxes) =>
        await CineStack(x, word, boxes.Select(box => (box.Name, box.Ints, "", Array.Empty<uint>())).ToArray());

    private async Task CineStack(int x, string word, (string Name, int[] Ints, string Text) box) =>
        await CineStack(x, word, [(box.Name, box.Ints, box.Text, Array.Empty<uint>())]);

    private async Task CineStack(int x, string word, (string Name, int[] Ints, string Text, uint[] Picks) box) =>
        await CineStack(x, word, [box]);

    private async Task CineStack(int x, string word, (string Name, int[] Ints, string Text, uint[] Picks)[] boxes)
    {
        AddSpeechBox(CineSay + (uint)x, "wf_trg_says_something", new() { IntParams = [1, 0, 0], Text = word }, 0, x, 0);

        for (var index = 0; index < boxes.Length; index++) {
            var (name, ints, text, picks) = boxes[index];
            var id = CineBox + (uint)(x * 5 + index);
            PlaceSavedBox(id, name, x, 0, index + 1);
            Assert.Equal("saved", await SaveCine(id, name, ints, text, picks));
        }

        _client.Packets.Clear();
    }

    private async Task ConditionStack(int x, string word, string condition, int[] ints, uint[] picks, string message)
    {
        AddSpeechBox(CineSay + (uint)x, "wf_trg_says_something", new() { IntParams = [1, 0, 0], Text = word }, 0, x, 0);
        var id = CineBox + (uint)(x * 5);
        PlaceSavedBox(id, condition, x, 0, 1);
        Assert.Equal("saved", await SaveCine(id, condition, ints, "", picks));
        AddSpeechBox(CineText + (uint)x, "wf_act_show_message", new() { IntParams = [0, 1, 34, -1], Text = message }, 2, x, 0);
        _client.Packets.Clear();
    }

    private async Task SkipStack(int x)
    {
        PlaceSavedBox(CineSay + (uint)x, "wf_trg_cine_skip_camera", x, 0, 0);
        Assert.Equal("saved", await SaveCine(CineSay + (uint)x, "wf_trg_cine_skip_camera", [], "", []));
        AddSpeechBox(CineText + (uint)x, "wf_act_show_message", new() { IntParams = [0, 1, 34, -1], Text = "SKIPPED" }, 1, x, 0);
        _client.Packets.Clear();
    }

    // The editor save envelope with the box's default sources and empty variable slots. Picks go to the first furni slot.
    private async Task<string> SaveCine(uint id, string name, int[] ints, string text = "", uint[]? picks = null)
    {
        Assert.True(WiredBoxRegistry.TryGet(name, out var descriptor));
        var defaults = WiredNativeEditorProjection.DefaultNative(descriptor);
        picks ??= [];
        object[] body =
        [
            (int)id, ints.Length, .. ints.Cast<object>(), text, picks.Length, .. picks.Select(pick => (object)(int)pick),
            .. descriptor.Category == WiredBoxCategory.Trigger ? Array.Empty<object>() : [0],
            defaults.FurniSourceTypes.Length, .. defaults.FurniSourceTypes.Select((type, slot) => (object)(slot == 0 && picks.Length > 0 ? 100 : type)),
            defaults.UserSourceTypes.Length, .. defaults.UserSourceTypes.Select(type => (object)type),
            defaults.VariableIds.Length, .. defaults.VariableIds.Select(_ => (object)WiredVariableAbsent.WireId),
            0
        ];
        var service = new WiredConfigurationService(TestWiredConfigurationStore.Instance, null!, new FakeWordFilter(),
            TestLogging.For<WiredConfigurationService>());
        _client.Packets.Clear();

        switch (descriptor.Category) {
            case WiredBoxCategory.Trigger:
                await new SaveWiredTriggerConfigEvent(service).Parse(_client, ClientPacket(body));
                break;
            case WiredBoxCategory.Condition:
                await new SaveWiredConditionConfigEvent(service).Parse(_client, ClientPacket(body));
                break;
            default:
                await new SaveWiredEffectConfigEvent(service).Parse(_client, ClientPacket(body));
                break;
        }

        return SaveAnswer();
    }

    // The last context bytes of an editor, before the frame's own int list that ends the packet.
    private async Task<byte[]> EditorTail(uint id, string name, int length)
    {
        _client.Packets.Clear();
        await new OpenWiredEvent().Parse(_room, _client, ClientPacket((int)id));
        var editor = Assert.Single(_client.Packets, packet => packet.Header is ServerPacketHeader.WiredEffectConfigComposer
            or ServerPacketHeader.WiredConditionConfigComposer);

        var frame = 4 * (1 + WiredNativeEditorProjection.FrameDefaults(name, WiredNativeEditorProjection.Metadata(name)).Length);

        return editor.Body[^(length + frame)..^frame];
    }

    private void ClearPackets(TestClient visitorClient)
    {
        _client.Packets.Clear();
        visitorClient.Packets.Clear();
    }

    // Each operation as "code params" with the speech text in quotes.
    private static string[] CinematicOps(TestClient client) => [.. client.Packets
        .Where(packet => packet.Header == ServerPacketHeader.CinematicWiredComposer)
        .SelectMany(packet =>
        {
            var frame = new FlashIncomingPacket { Buffer = packet.Body };
            Assert.Equal((int)RoomId, frame.ReadInt());
            var operations = new List<string>();

            for (var count = frame.ReadInt(); count > 0; count--) {
                var code = frame.ReadInt();
                var values = new int[frame.ReadInt()];

                for (var index = 0; index < values.Length; index++) {
                    values[index] = frame.ReadInt();
                }

                var text = code == CinematicWiredOperation.SpeechCode ? $" '{frame.ReadString()}'" : "";
                operations.Add($"{code} {string.Join(',', values)}{text}");
            }

            Assert.False(frame.HasDataRemaining());

            return operations;
        })];

    private static string[] TraxSamples(TestClient client) => [.. client.Packets
        .Where(packet => packet.Header == ServerPacketHeader.WiredPlayTraxSoundComposer)
        .Select(packet =>
        {
            var frame = new FlashIncomingPacket { Buffer = packet.Body };
            var sample = $"{frame.ReadInt()} {frame.ReadInt()}";
            Assert.False(frame.HasDataRemaining());

            return sample;
        })];

    private static string[] CineMessages(TestClient client) => [.. GroupMessages(client).Where(text => text is not ("check" or "go"))];

    // The text and the speech indicator colour of a chat body, which follows the hideUsername flag and the location.
    private static (string Text, int? Indicator) ChatIndicator(byte[] body)
    {
        var frame = new FlashIncomingPacket { Buffer = body };
        frame.ReadInt();
        var text = frame.ReadString();
        frame.ReadInt();
        frame.ReadInt();
        Assert.Equal(0, frame.ReadInt());
        frame.ReadInt();
        frame.ReadInt();
        frame.ReadInt();

        if (!frame.HasDataRemaining()) {
            return (text, null);
        }

        Assert.False(frame.ReadBool());
        Assert.Equal((-1, -1), (frame.ReadInt(), frame.ReadInt()));
        var indicator = frame.ReadInt();
        Assert.False(frame.HasDataRemaining());

        return (text, indicator);
    }
}
