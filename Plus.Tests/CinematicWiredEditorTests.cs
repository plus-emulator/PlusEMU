using System.Collections.Immutable;
using Microsoft.Extensions.Logging.Abstractions;
using Plus.Communication.Packets;
using Plus.Communication.Packets.Incoming;
using Plus.Communication.Packets.Incoming.Rooms.Furni.Wired;
using Plus.Communication.Packets.Outgoing;
using Plus.Communication.Packets.Outgoing.Rooms.Furni.Wired;
using Plus.HabboHotel.Items.Wired.Cinematic;
using Plus.HabboHotel.Items.Wired.Configuration;
using Xunit;

namespace Plus.Tests;

// The cinematic boxes, the user effect boxes and Play Trax Sound: Habbo's codes, the editor shape the client reads, the save checks
// with Habbo's error keys, the Trax sample ids and the new packets.
public sealed class CinematicWiredEditorTests
{
    public static TheoryData<string, WiredBoxCategory, int> Codes => new()
    {
        { "wf_act_cine_stop_camera", WiredBoxCategory.Action, 70 },
        { "wf_act_cine_camera_shake", WiredBoxCategory.Action, 71 },
        { "wf_act_cine_move_camera", WiredBoxCategory.Action, 72 },
        { "wf_act_cine_follow_object", WiredBoxCategory.Action, 73 },
        { "wf_act_cine_zoom_camera", WiredBoxCategory.Action, 74 },
        { "wf_act_cine_camera_fx", WiredBoxCategory.Action, 75 },
        { "wf_act_cine_control_camera", WiredBoxCategory.Action, 76 },
        { "wf_act_user_walk_to_furni", WiredBoxCategory.Action, 78 },
        { "wf_act_cine_darkness", WiredBoxCategory.Action, 79 },
        { "wf_act_cine_speech", WiredBoxCategory.Action, 80 },
        { "wf_act_move_furni_towards", WiredBoxCategory.Action, 81 },
        { "wf_act_set_speech_visibility", WiredBoxCategory.Action, 82 },
        { "wf_act_give_user_effect", WiredBoxCategory.Action, 83 },
        { "wf_act_give_user_effect_sandbox", WiredBoxCategory.Action, 84 },
        { "wf_act_play_trax_sound", WiredBoxCategory.Action, 85 },
        { "wf_act_cine_close_speech", WiredBoxCategory.Action, 86 },
        { "wf_cnd_cine_camera_controlled", WiredBoxCategory.Condition, 48 },
        { "wf_cnd_user_has_effect", WiredBoxCategory.Condition, 49 },
        { "wf_cnd_cine_no_camera_control", WiredBoxCategory.Condition, 51 },
        { "wf_cnd_not_user_has_effect", WiredBoxCategory.Condition, 52 },
        { "wf_trg_cine_skip_camera", WiredBoxCategory.Trigger, 34 }
    };

    [Theory]
    [MemberData(nameof(Codes))]
    public void EachBoxUsesItsHabboCodeAndIsMarkedAsReadFromTheClientOnly(string name, WiredBoxCategory category, int code)
    {
        Assert.True(WiredBoxRegistry.TryGet(name, out var descriptor), name);
        Assert.Equal((category, code), (descriptor.Category, descriptor.EditorCode));
        Assert.True(WiredNativeEditorProjection.Supports(name));
        Assert.Equal(WiredEvidenceLevel.AirSourceOnly, WiredEvidenceRegistry.LevelOf(name));
    }

    // Owned ints, furni source slots, user source slots and variable slots of a fresh box.
    public static TheoryData<string, int[], int[], int[], int> Shapes => new()
    {
        { "wf_act_cine_control_camera", [0, 0, 0, 200, 800, 0, 0, 0, 0, 0], [], [0], 0 },
        { "wf_act_cine_stop_camera", [800, 0], [], [0], 0 },
        { "wf_act_cine_camera_shake", [1000, 8], [], [0], 0 },
        { "wf_act_cine_move_camera", [800, 1, 0], [100], [0, 0], 0 },
        { "wf_act_cine_follow_object", [0], [100], [0, 0], 0 },
        { "wf_act_cine_zoom_camera", [800, 200], [], [0], 0 },
        { "wf_act_cine_camera_fx", [0, 1000, 50, 0], [], [0], 0 },
        { "wf_act_cine_darkness", [0, 0, 80, -10, 0, 3, -10, 0, 0, 0, 0], [0, 0, 100], [0, 0, 0, 0], 2 },
        { "wf_act_cine_speech", [1, 1, 4000, 1, 0, 1000, 0, 0, 0, -10, 0, 0], [0, 0], [0, 0, 0], 2 },
        { "wf_act_cine_close_speech", [1], [0], [0, 0], 0 },
        { "wf_act_user_walk_to_furni", [], [100], [0], 0 },
        { "wf_act_move_furni_towards", [1, 1], [100, 0], [0], 0 },
        { "wf_act_set_speech_visibility", [0], [], [0], 0 },
        { "wf_act_give_user_effect", [0, 0], [100], [0], 0 },
        { "wf_act_give_user_effect_sandbox", [0], [], [0], 0 },
        { "wf_act_play_trax_sound", [80, 0, 1, -10, 0, 0], [100, 0], [0, 0], 1 },
        { "wf_cnd_cine_camera_controlled", [], [], [0], 0 },
        { "wf_cnd_cine_no_camera_control", [], [], [0], 0 },
        { "wf_cnd_user_has_effect", [0, 0], [100], [0], 0 },
        { "wf_cnd_not_user_has_effect", [0, 0], [100], [0], 0 },
        { "wf_trg_cine_skip_camera", [], [], [], 0 }
    };

    [Theory]
    [MemberData(nameof(Shapes))]
    public void AFreshBoxOpensWithTheSlotsTheClientEditorReads(string name, int[] ints, int[] furni, int[] users, int variables)
    {
        Assert.True(WiredBoxRegistry.TryGet(name, out var descriptor));
        var native = WiredNativeEditorProjection.DefaultNative(descriptor);

        Assert.Equal(ints, native.OwnedIntParams.ToArray());
        Assert.Equal(furni, native.FurniSourceTypes.ToArray());
        Assert.Equal(users, native.UserSourceTypes.ToArray());
        Assert.Equal(variables, native.VariableIds.Length);
        Assert.StartsWith("ok", WiredR102EditorSave.Show(WiredR102EditorSave.Save(name, ints)));
    }

    [Theory]
    [InlineData("wf_cnd_cine_camera_controlled")]
    [InlineData("wf_cnd_user_has_effect")]
    public void TheConditionsCountUsers(string name) => Assert.Equal(2, WiredNativeEditorProjection.Metadata(name).QuantifierType);

    // Values inside the editor's ranges save; values outside them are refused.
    public static TheoryData<string, int[], bool> Ranges => new()
    {
        { "wf_act_cine_control_camera", [1, 1, 1, 50, 20000, 1, 1, 1, 1, 1], true },
        { "wf_act_cine_control_camera", [1, 1, 1, 1600, 0, 1, 1, 1, 1, 1], true },
        { "wf_act_cine_control_camera", [0, 0, 0, 49, 800, 0, 0, 0, 0, 0], false },
        { "wf_act_cine_control_camera", [0, 0, 0, 1601, 800, 0, 0, 0, 0, 0], false },
        { "wf_act_cine_control_camera", [0, 0, 0, 200, 20001, 0, 0, 0, 0, 0], false },
        { "wf_act_cine_control_camera", [2, 0, 0, 200, 800, 0, 0, 0, 0, 0], false },
        // The chat bar stays enabled only while room speech stays visible.
        { "wf_act_cine_control_camera", [0, 1, 0, 200, 800, 0, 0, 0, 0, 0], false },
        { "wf_act_cine_stop_camera", [20000, 1], true },
        { "wf_act_cine_stop_camera", [20001, 0], false },
        { "wf_act_cine_camera_shake", [60000, 20], true },
        { "wf_act_cine_camera_shake", [1000, 0], false },
        { "wf_act_cine_camera_shake", [1000, 21], false },
        { "wf_act_cine_camera_shake", [60001, 8], false },
        { "wf_act_cine_move_camera", [100, 4, 1], true },
        { "wf_act_cine_move_camera", [800, 0, 0], true },
        { "wf_act_cine_move_camera", [99, 1, 0], false },
        { "wf_act_cine_move_camera", [800, 5, 0], false },
        { "wf_act_cine_zoom_camera", [0, 50], true },
        { "wf_act_cine_zoom_camera", [800, 1700], false },
        { "wf_act_cine_camera_fx", [9, 0, 100, 0], true },
        { "wf_act_cine_camera_fx", [5, 60000, 0, 1], true },
        { "wf_act_cine_camera_fx", [7, 1000, 50, 0], false },
        { "wf_act_cine_camera_fx", [0, 0, 50, 0], false },
        { "wf_act_cine_camera_fx", [0, 999, 50, 0], false },
        { "wf_act_cine_camera_fx", [0, 1000, 101, 0], false },
        { "wf_act_cine_darkness", [0, 0, 100, -10, 0, 25, -10, 3, 2, 1, 1], true },
        { "wf_act_cine_darkness", [0, 0, 101, -10, 0, 3, -10, 0, 0, 0, 0], false },
        { "wf_act_cine_darkness", [0, 0, 80, -10, 0, 26, -10, 0, 0, 0, 0], false },
        { "wf_act_cine_darkness", [0, 0, 80, -10, 0, 0, -10, 0, 0, 0, 0], false },
        { "wf_act_cine_darkness", [0, 0, 80, -10, 0, 3, -10, 4, 0, 0, 0], false },
        { "wf_act_cine_speech", [0, 0, 1000, 0, 0, 0, 1, 0, 5, -10, 1, 31], true },
        { "wf_act_cine_speech", [1, 1, 999, 0, 0, 1000, 0, 0, 0, -10, 0, 0], false },
        { "wf_act_cine_speech", [1, 1, 4000, 0, 1, 60001, 0, 0, 0, -10, 0, 0], false },
        { "wf_act_cine_speech", [1, 1, 4000, 0, 0, 1000, 0, 0, 0, -10, 2, 0], false },
        { "wf_act_cine_speech", [1, 1, 4000, 0, 0, 1000, 0, 0, 0, -10, 0, 32], false },
        { "wf_act_move_furni_towards", [0, 100], true },
        { "wf_act_move_furni_towards", [1, 0], false },
        { "wf_act_move_furni_towards", [1, 101], false },
        { "wf_act_give_user_effect_sandbox", [int.MaxValue], true }
    };

    [Theory]
    [MemberData(nameof(Ranges))]
    public void TheEditorRangesDecideTheSave(string name, int[] ints, bool saved) =>
        Assert.Equal(saved, WiredR102EditorSave.Save(name, ints).Accepted);

    [Fact]
    public void ASpeechSavesAtMost400CharactersOnEightLines()
    {
        int[] ints = [1, 1, 4000, 1, 0, 1000, 0, 0, 0, -10, 0, 0];

        Assert.True(WiredR102EditorSave.Save("wf_act_cine_speech", ints, text: new string('a', 400)).Accepted);
        Assert.False(WiredR102EditorSave.Save("wf_act_cine_speech", ints, text: new string('a', 401)).Accepted);
        Assert.True(WiredR102EditorSave.Save("wf_act_cine_speech", ints, text: string.Join('\n', Enumerable.Repeat("a", 8))).Accepted);
        Assert.False(WiredR102EditorSave.Save("wf_act_cine_speech", ints, text: string.Join('\n', Enumerable.Repeat("a", 9))).Accepted);
    }

    [Fact]
    public void SetSpeechVisibilityAlwaysStoresNoDelay() =>
        Assert.Equal(0, Stored("wf_act_set_speech_visibility", [3], delay: 4).Delay);

    // The keys Habbo answers a refused save with.
    public static TheoryData<string, int[], int[]?, string?> Refusals => new()
    {
        { "wf_act_set_speech_visibility", [8], null, null },
        { "wf_act_set_speech_visibility", [9], null, WiredCinematicRules.InvalidColour },
        { "wf_act_set_speech_visibility", [-1], null, WiredCinematicRules.InvalidColour },
        { "wf_act_give_user_effect", [0, 0], null, null },
        { "wf_act_give_user_effect", [218, 0], null, null },
        { "wf_act_give_user_effect", [999, 0], null, WiredCinematicRules.InvalidEffect },
        { "wf_act_give_user_effect", [0, 1], [100], WiredCinematicRules.RequireFxFurni },
        { "wf_act_give_user_effect", [0, 1], [200], null },
        { "wf_cnd_user_has_effect", [999, 0], null, WiredCinematicRules.InvalidEffect },
        { "wf_cnd_not_user_has_effect", [0, 1], [100], WiredCinematicRules.RequireFxFurni },
        { "wf_act_give_user_effect_sandbox", [0], null, null },
        { "wf_act_give_user_effect_sandbox", [-1], null, WiredCinematicRules.InvalidSandboxEffect },
        { "wf_act_play_trax_sound", [80, 0, 1, -10, 1, 0], null, null },
        { "wf_act_play_trax_sound", [72, 0, 9, -10, 1, 0], null, null },
        { "wf_act_play_trax_sound", [73, 0, 1, -10, 1, 0], null, WiredCinematicRules.InvalidTraxConfiguration },
        { "wf_act_play_trax_sound", [0, 0, 1, -10, 1, 0], null, WiredCinematicRules.InvalidTraxConfiguration },
        { "wf_act_play_trax_sound", [80, 0, 10, -10, 1, 0], null, WiredCinematicRules.InvalidTraxConfiguration },
        { "wf_act_play_trax_sound", [80, 0, 0, -10, 1, 0], null, WiredCinematicRules.InvalidTraxConfiguration }
    };

    [Theory]
    [MemberData(nameof(Refusals))]
    public void ARefusedSaveGetsHabbosKey(string name, int[] ints, int[]? furni, string? key)
    {
        Assert.True(WiredBoxRegistry.TryGet(name, out var descriptor));
        var native = WiredNativeEditorProjection.DefaultNative(descriptor) with
        {
            OwnedIntParams = [.. ints],
            FurniSourceTypes = furni is null ? WiredNativeEditorProjection.DefaultNative(descriptor).FurniSourceTypes : [.. furni]
        };

        Assert.Equal(key, WiredCinematicRules.SaveRefusal(name, native));
        Assert.Equal(key, WiredNativeEditorProjection.SaveRefusal(descriptor, native));
    }

    [Fact]
    public void AnFxFurniPickSatisfiesTheFxFurniRule()
    {
        Assert.True(WiredBoxRegistry.TryGet("wf_act_give_user_effect", out var descriptor));
        var native = WiredNativeEditorProjection.DefaultNative(descriptor) with { OwnedIntParams = [0, 1], PrimaryItems = [new(5, false)] };

        Assert.Null(WiredCinematicRules.SaveRefusal("wf_act_give_user_effect", native));
    }

    [Theory]
    [InlineData(1, 1, 1)]
    [InlineData(1, 9, 9)]
    [InlineData(2, 1, 10)]
    [InlineData(72, 9, 648)]
    [InlineData(80, 1, 737)]
    [InlineData(80, 9, 745)]
    [InlineData(81, 1, 746)]
    [InlineData(81, 9, 754)]
    [InlineData(80, 0, 0)]
    [InlineData(80, 10, 0)]
    [InlineData(73, 1, 0)]
    [InlineData(79, 1, 0)]
    [InlineData(0, 1, 0)]
    public void ATraxSampleIdComesFromItsPackAndIndexLikeHabbo(int pack, int index, int sample) =>
        Assert.Equal(sample, WiredCinematicRules.TraxSampleId(pack, index));

    [Fact]
    public void TheTraxPacksAreTheEditorList()
    {
        Assert.All(Enumerable.Range(1, 72).Append(80).Append(81), pack => Assert.True(WiredCinematicRules.IsTraxPack(pack)));
        Assert.All(new[] { 0, 73, 79, 82, -1 }, pack => Assert.False(WiredCinematicRules.IsTraxPack(pack)));
    }

    [Fact]
    public void TheNewPacketsUseTheirHabboHeaderIds()
    {
        Assert.Equal((848u, 2303u), (ServerPacketHeader.CinematicWiredComposer, ServerPacketHeader.WiredPlayTraxSoundComposer));
        Assert.Equal((1992u, 628u), (ClientPacketHeader.CompleteCinematicSpeechEvent, ClientPacketHeader.SkipCinematicCameraEvent));
        using var manager = new PacketManager([new CompleteCinematicSpeechEvent(), new SkipCinematicCameraEvent()], NullLogger<PacketManager>.Instance);

        Assert.True(manager.IsRegistered(1992));
        Assert.True(manager.IsRegistered(628));
    }

    [Fact]
    public void CinematicWiredWritesEachOperationAndTheTextOnlyForSpeech() => Assert.Equal(
        new object[] { 42, 3, 71, 2, 1000, 8, 80, 7, 100, 3, 4000, 1, -1, 7, 0, "Hi", 70, 0 },
        Writes(new CinematicWiredComposer(42, [new(71, [1000, 8]), new(80, [100, 3, 4000, 1, -1, 7, 0], "Hi"), new(70, [])])));

    [Fact]
    public void WiredPlayTraxSoundWritesTheRoomAndTheSample() =>
        Assert.Equal(new object[] { 42, 739 }, Writes(new WiredPlayTraxSoundComposer(42, 739)));

    private static WiredConfiguration Stored(string name, int[] ints, int delay)
    {
        Assert.True(WiredBoxRegistry.TryGet(name, out var descriptor));
        var native = WiredNativeEditorProjection.DefaultNative(descriptor) with { OwnedIntParams = [.. ints], Delay = delay };
        Assert.True(WiredNativeEditorProjection.TryCompile(1, descriptor, native, out var runtime));

        return runtime;
    }

    private static List<object> Writes(IServerPacket composer)
    {
        var packet = new HabbiconTestSupport.RecordingPacket();
        composer.Compose(packet);

        return packet.Writes;
    }
}
