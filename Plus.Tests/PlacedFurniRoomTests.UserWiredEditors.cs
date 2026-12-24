using System.Buffers.Binary;
using Plus.Communication.Packets.Incoming.Rooms.Furni.Wired;
using Plus.Communication.Packets.Outgoing;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.Wired;
using Plus.HabboHotel.Items.Wired.Configuration;
using Xunit;

namespace Plus.Tests;

// The save rules and editors of Give Effect to User, User Has Effect, Move Furni Towards and Set Speech Visibility.
public partial class PlacedFurniRoomTests
{
    private const uint FxWater = 1170, FxBox = 1171;
    private const string GiveUserEffect = "wf_act_give_user_effect";
    private const string MoveTowards = "wf_act_move_furni_towards";
    private const string SpeechVisibility = "wf_act_set_speech_visibility";
    private const string HasEffect = "wf_cnd_user_has_effect";
    private const string HasNoEffect = "wf_cnd_not_user_has_effect";

    // Sent ints, picks, furni sources, user sources and delay or quantifier; then the error key, or the stored
    // form: ints, furni sources, user sources, delay or quantifier, and the number of picks.
    public static TheoryData<string, int[], int, int[], int[], int, string?, string> UserWiredSaves => new()
    {
        { "wf_act_give_user_effect", [0, 0], 0, [100], [0], 0, null, "0,0|100|0|0|0" },
        { "wf_act_give_user_effect", [1, 0], 0, [100], [0], 0, null, "1,0|100|0|0|0" },
        { "wf_act_give_user_effect", [235, 0], 0, [100], [0], 0, null, "235,0|100|0|0|0" },
        { "wf_act_give_user_effect", [19, 0], 0, [100], [0], 0, "wiredfurni.error.user_effect.invalid_effect", "" },
        { "wf_act_give_user_effect", [-1, 0], 0, [100], [0], 0, "wiredfurni.error.user_effect.invalid_effect", "" },
        { "wf_act_give_user_effect", [99999, 0], 0, [100], [0], 0, "wiredfurni.error.user_effect.invalid_effect", "" },
        { "wf_act_give_user_effect", [], 0, [100], [0], 0, null, "0,0|100|0|0|0" },
        { "wf_act_give_user_effect", [5], 0, [100], [0], 0, null, "5,0|100|0|0|0" },
        { "wf_act_give_user_effect", [5, 0, 7, 8], 0, [100], [0], 0, null, "5,0|100|0|0|0" },
        { "wf_act_give_user_effect", [0, 1], 0, [100], [0], 0, "wiredfurni.error.user_effect.require_fx_furni", "" },
        { "wf_act_give_user_effect", [5, 1], 0, [100], [0], 0, "wiredfurni.error.user_effect.require_fx_furni", "" },
        { "wf_act_give_user_effect", [9999, 1], 0, [200], [0], 0, null, "9999,1|200|0|0|0" },
        { "wf_act_give_user_effect", [0, 2], 0, [200], [0], 0, null, "0,1|200|0|0|0" },
        { "wf_act_give_user_effect", [0, -1], 0, [200], [0], 0, null, "0,1|200|0|0|0" },
        { "wf_act_give_user_effect", [0, 1], 1, [100], [0], 0, "wiredfurni.error.user_effect.require_fx_furni", "" },
        { "wf_act_give_user_effect", [1, 0], 1, [100], [0], 0, null, "1,0|100|0|0|1" },
        { "wf_act_give_user_effect", [0, 1], 0, [0], [0], 0, null, "0,1|0|0|0|0" },
        { "wf_act_give_user_effect", [0, 1], 0, [200], [0], 0, null, "0,1|200|0|0|0" },
        { "wf_act_give_user_effect", [0, 1], 0, [201], [0], 0, null, "0,1|201|0|0|0" },
        { "wf_act_give_user_effect", [1, 0], 0, [101], [0], 0, "wiredfurni.error.invalid_furni_source", "" },
        { "wf_act_give_user_effect", [1, 0], 0, [], [], 0, null, "1,0|100|0|0|0" },
        { "wf_act_give_user_effect", [1, 0], 0, [100], [200], 120, null, "1,0|100|200|120|0" },
        { "wf_act_give_user_effect", [1, 0], 0, [100], [0], 121, "wiredfurni.error.invalid_delay", "" },
        { "wf_act_give_user_effect", [1, 0], 0, [100], [0, 200], 0, "wiredfurni.error.invalid_user_source_count", "" },
        { "wf_act_give_user_effect", [19, 0], 0, [100], [0], 121, "wiredfurni.error.invalid_delay", "" },
        { "wf_act_give_user_effect", [19, 0], 0, [100, 0], [0], 0, "wiredfurni.error.invalid_furni_source_count", "" },
        { "wf_cnd_user_has_effect", [5, 0], 0, [100], [0], 0, null, "5,0|100|0|0|0" },
        { "wf_cnd_user_has_effect", [19, 0], 0, [100], [0], 0, "wiredfurni.error.user_effect.invalid_effect", "" },
        { "wf_cnd_user_has_effect", [19, 0], 0, [100], [0], 1, "wiredfurni.error.user_effect.invalid_effect", "" },
        { "wf_cnd_user_has_effect", [], 0, [100], [0], 1, null, "0,0|100|0|1|0" },
        { "wf_cnd_user_has_effect", [0, 1], 0, [100], [0], 0, "wiredfurni.error.user_effect.require_fx_furni", "" },
        { "wf_cnd_user_has_effect", [0, 1], 1, [100], [0], 0, "wiredfurni.error.user_effect.require_fx_furni", "" },
        { "wf_cnd_user_has_effect", [99, 1], 0, [200], [0], 0, null, "99,1|200|0|0|0" },
        { "wf_cnd_user_has_effect", [1, 0], 0, [100], [0], 2, null, "1,0|100|0|2|0" },
        { "wf_cnd_user_has_effect", [1, 0], 0, [100], [0], -1, null, "1,0|100|0|0|0" },
        { "wf_cnd_user_has_effect", [1, 0], 0, [101], [0], 0, "wiredfurni.error.invalid_furni_source", "" },
        { "wf_cnd_user_has_effect", [1, 0], 0, [100], [0], 0, null, "1,0|100|0|0|0" },
        { "wf_cnd_not_user_has_effect", [0, 1], 0, [100], [0], 0, "wiredfurni.error.user_effect.require_fx_furni", "" },
        { "wf_cnd_not_user_has_effect", [0, 1], 1, [100], [0], 0, "wiredfurni.error.user_effect.require_fx_furni", "" },
        { "wf_cnd_not_user_has_effect", [99, 1], 0, [200], [0], 0, null, "99,1|200|0|0|0" },
        { "wf_cnd_not_user_has_effect", [1, 0], 0, [100], [0], 2, null, "1,0|100|0|2|0" },
        { "wf_cnd_not_user_has_effect", [1, 0], 0, [100], [0], -1, null, "1,0|100|0|0|0" },
        { "wf_cnd_not_user_has_effect", [1, 0], 0, [101], [0], 0, "wiredfurni.error.invalid_furni_source", "" },
        { "wf_cnd_not_user_has_effect", [1, 0], 0, [100], [0], 0, null, "1,0|100|0|0|0" },
        { "wf_act_move_furni_towards", [1, 1], 0, [100, 0], [0], 0, null, "1,1|100,0|0|0|0" },
        { "wf_act_move_furni_towards", [1, 0], 0, [100, 0], [0], 0, null, "1,1|100,0|0|0|0" },
        { "wf_act_move_furni_towards", [1, 100], 0, [100, 0], [0], 0, null, "1,100|100,0|0|0|0" },
        { "wf_act_move_furni_towards", [1, 101], 0, [100, 0], [0], 0, null, "1,100|100,0|0|0|0" },
        { "wf_act_move_furni_towards", [1, -1], 0, [100, 0], [0], 0, null, "1,1|100,0|0|0|0" },
        { "wf_act_move_furni_towards", [], 0, [100, 0], [0], 0, null, "1,1|100,0|0|0|0" },
        { "wf_act_move_furni_towards", [0], 0, [100, 0], [0], 0, null, "0,1|100,0|0|0|0" },
        { "wf_act_move_furni_towards", [2, 5], 0, [100, 0], [0], 0, null, "1,5|100,0|0|0|0" },
        { "wf_act_move_furni_towards", [-1, 5], 0, [100, 0], [0], 0, null, "1,5|100,0|0|0|0" },
        { "wf_act_move_furni_towards", [1, 1], 0, [100], [0], 0, null, "1,1|100,0|0|0|0" },
        { "wf_act_move_furni_towards", [1, 1], 0, [], [], 0, null, "1,1|100,0|0|0|0" },
        { "wf_act_move_furni_towards", [0, 1], 0, [101, 101], [0], 0, null, "0,1|101,101|0|0|0" },
        { "wf_act_move_furni_towards", [0, 1], 1, [100, 100], [0], 0, null, "0,1|100,100|0|0|1" },
        { "wf_act_move_furni_towards", [0, 1], 0, [100, 0, 0], [0], 0, "wiredfurni.error.invalid_furni_source_count", "" },
        { "wf_act_move_furni_towards", [1, 1], 0, [100, 0], [100], 0, "wiredfurni.error.invalid_user_source", "" },
        { "wf_act_move_furni_towards", [1, 1], 0, [100, 0], [0], 120, null, "1,1|100,0|0|120|0" },
        { "wf_act_move_furni_towards", [1, 101], 0, [100, 0], [0], 121, "wiredfurni.error.invalid_delay", "" },
        { "wf_act_move_furni_towards", [1, 3, 9], 0, [200, 201], [201], 0, null, "1,3|200,201|201|0|0" },
        { "wf_act_set_speech_visibility", [0], 0, [], [0], 0, null, "0||0|0|0" },
        { "wf_act_set_speech_visibility", [8], 0, [], [0], 0, null, "8||0|0|0" },
        { "wf_act_set_speech_visibility", [9], 0, [], [0], 0, "wiredfurni.error.speech_visibility.invalid_color", "" },
        { "wf_act_set_speech_visibility", [-1], 0, [], [0], 0, "wiredfurni.error.speech_visibility.invalid_color", "" },
        { "wf_act_set_speech_visibility", [], 0, [], [0], 0, null, "0||0|0|0" },
        { "wf_act_set_speech_visibility", [3, 4], 1, [], [0], 0, null, "3||0|0|1" },
        { "wf_act_set_speech_visibility", [1], 0, [], [0], 5, "wiredfurni.error.invalid_delay", "" },
        { "wf_act_set_speech_visibility", [1], 0, [], [0], 121, "wiredfurni.error.invalid_delay", "" },
        { "wf_act_set_speech_visibility", [1], 0, [0], [0], 0, "wiredfurni.error.invalid_furni_source_count", "" },
        { "wf_act_set_speech_visibility", [1], 0, [], [], 0, null, "1||0|0|0" },
        { "wf_act_set_speech_visibility", [1], 0, [], [100], 0, "wiredfurni.error.invalid_user_source", "" },
        { "wf_act_set_speech_visibility", [1], 0, [], [200], 0, null, "1||200|0|0" }
    };

    [Theory]
    [MemberData(nameof(UserWiredSaves))]
    public async Task AUserWiredSaveIsStoredOrRefusedLikeHabbo(string name, int[] ints, int picks, int[] furni, int[] users, int delay, string? key,
        string stored)
    {
        CinematicRoom();
        PlaceSavedBox(FxBox, name, 0, 0, 1);

        var answer = await SaveRaw(FxBox, name, ints, Enumerable.Repeat(CineFurni, picks).ToArray(), furni, users, delay);

        Assert.Equal(key ?? "saved", answer);

        if (key is null) {
            var native = Native(FxBox);
            Assert.Equal(stored, string.Join('|', string.Join(',', native.OwnedIntParams), string.Join(',', native.FurniSourceTypes),
                string.Join(',', native.UserSourceTypes), native.Delay ?? native.Quantifier ?? 0, native.PrimaryItems.Length));
            Assert.Equal("", native.Text);
        }
    }

    [Theory]
    [InlineData(GiveUserEffect, new[] { 0, 1 }, 3051)]
    [InlineData(MoveTowards, new[] { 1, 101 }, 3051)]
    [InlineData(HasEffect, new[] { 1, 0 }, 3052)]
    public async Task AnUnknownFurniSourceOfAUserWiredIsAnErrorReport(string name, int[] ints, int saveType)
    {
        CinematicRoom();
        PlaceSavedBox(FxBox, name, 0, 0, 1);

        await SaveRaw(FxBox, name, ints, [], [99], [0], 0);

        var report = Assert.Single(_client.Packets, packet => packet.Header == ServerPacketHeader.ErrorReportComposer);
        Assert.Equal((saveType, 1), (BinaryPrimitives.ReadInt32BigEndian(report.Body), BinaryPrimitives.ReadInt32BigEndian(report.Body.AsSpan(4))));
    }

    [Theory]
    [InlineData(GiveUserEffect)]
    [InlineData(HasEffect)]
    [InlineData(HasNoEffect)]
    public async Task AFurniPickNeedsAFixedEffectOnEveryPickedFurni(string name)
    {
        CinematicRoom();
        FxFurni(FxWater, 30);
        PlaceSavedBox(FxBox, name, 0, 0, 1);

        Assert.Equal("saved", await SaveRaw(FxBox, name, [0, 1], [FxWater], [100], [0], 0));
        Assert.Equal("wiredfurni.error.user_effect.require_fx_furni", await SaveRaw(FxBox, name, [0, 1], [FxWater, CineFurni], [100], [0], 0));
    }

    // Context 13: the effects of the list, in the order of the editor.
    [Theory]
    [InlineData(GiveUserEffect)]
    [InlineData(HasEffect)]
    [InlineData(HasNoEffect)]
    public async Task TheEffectEditorsCarryTheEffectList(string name)
    {
        CinematicRoom();
        PlaceSavedBox(FxBox, name, 0, 0, 1);
        int[] list = [0, 1, 2, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 53, 64, 65, 89, 92, 162, 186, 196, 235, 3, 17, 18];

        var tail = await EditorTail(FxBox, name, 4 * (3 + list.Length));

        Assert.Equal([1, 13, list.Length, .. list], Enumerable.Range(0, tail.Length / 4).Select(index => BinaryPrimitives.ReadInt32BigEndian(tail.AsSpan(index * 4))));
    }

    // Context 12: true while the stack has a User Says Keyword trigger, also without a keyword.
    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public async Task TheSpeechVisibilityEditorSaysWhetherTheStackHasAKeywordTrigger(bool trigger, byte flag)
    {
        CinematicRoom();

        if (trigger) {
            AddSpeechBox(CineSay, "wf_trg_says_something", new() { IntParams = [1, 0, 0], Text = "" }, 0, 0, 0);
        }

        PlaceSavedBox(FxBox, SpeechVisibility, 0, 0, 1);

        Assert.Equal([0, 0, 0, 1, 0, 0, 0, 12, flag], await EditorTail(FxBox, SpeechVisibility, 9));
    }

    [Theory]
    [InlineData(GiveUserEffect, 83, new[] { 0, 0 }, new[] { 100 })]
    [InlineData(MoveTowards, 81, new[] { 1, 1 }, new[] { 100, 0 })]
    [InlineData(SpeechVisibility, 82, new[] { 0 }, new int[0])]
    [InlineData(HasEffect, 49, new[] { 0, 0 }, new[] { 100 })]
    [InlineData(HasNoEffect, 52, new[] { 0, 0 }, new[] { 100 })]
    public void AFreshUserWiredOpensWithHabbosDefaults(string name, int code, int[] ints, int[] furni)
    {
        Assert.True(WiredBoxRegistry.TryGet(name, out var descriptor));
        var native = WiredNativeEditorProjection.DefaultNative(descriptor);
        var metadata = WiredNativeEditorProjection.Metadata(name);

        Assert.Equal((code, name == HasNoEffect), (WiredNativeEditorProjection.Code(name), metadata.Invert));
        Assert.Equal(ints, native.OwnedIntParams.ToArray());
        Assert.Equal(furni, native.FurniSourceTypes.ToArray());
        Assert.Equal(descriptor.Category == WiredBoxCategory.Condition ? 2 : 0, metadata.QuantifierType);
        Assert.All(metadata.FurniAllowed, slot => Assert.Equal(name == MoveTowards ? [0, 100, 101, 200, 201] : [0, 100, 200, 201], slot.ToArray()));
        Assert.Equal([0, 200, 201], Assert.Single(metadata.UsersAllowed).ToArray());
    }

    private Item FxFurni(uint id, int effect, int x = 3, int y = 0)
    {
        var item = Furni(id, InteractionType.StandingEffect, WiredBoxType.None);
        item.Definition.EffectId = effect;
        item.Definition.Walkable = true;
        item.Definition.Height = 0;
        Assert.True(_room.GetRoomItemHandler().SetFloorItem(null!, item, x, y, 0, true, false, false));

        return item;
    }

    private WiredNativeEditorConfiguration Native(uint id)
    {
        Assert.True(_room.GetWired().TryGet(id, out var box));

        return ((IWiredConfiguredItem)box).Configuration.Origin!.Native;
    }

    private async Task<string> SaveRaw(uint id, string name, int[] ints, uint[] picks, int[] furni, int[] users, int delay, uint[]? second = null)
    {
        Assert.True(WiredBoxRegistry.TryGet(name, out var descriptor));
        second ??= [];
        object[] body =
        [
            (int)id, ints.Length, .. ints.Cast<object>(), "text", picks.Length, .. picks.Select(pick => (object)(int)pick), delay,
            furni.Length, .. furni.Cast<object>(), users.Length, .. users.Cast<object>(), 0, second.Length, .. second.Select(pick => (object)(int)pick)
        ];
        var service = new WiredConfigurationService(TestWiredConfigurationStore.Instance, null!, new FakeWordFilter(),
            TestLogging.For<WiredConfigurationService>(), new EverySaveInItsOwnSlot());
        _client.Packets.Clear();

        if (descriptor.Category == WiredBoxCategory.Condition) {
            await new SaveWiredConditionConfigEvent(service).Parse(_client, ClientPacket(body));
        }
        else {
            await new SaveWiredEffectConfigEvent(service).Parse(_client, ClientPacket(body));
        }

        return SaveAnswer();
    }
}
