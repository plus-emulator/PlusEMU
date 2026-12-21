using System.Collections.Immutable;
using Plus.HabboHotel.Items.Wired.Configuration;

namespace Plus.HabboHotel.Items.Wired.Cinematic;

/// <summary>The fixed rules of the cinematic boxes, the user effect boxes and Play Trax Sound: names, codes, limits and save checks.</summary>
public static class WiredCinematicRules
{
    public const string StopCamera = "wf_act_cine_stop_camera";
    public const string CameraShake = "wf_act_cine_camera_shake";
    public const string MoveCamera = "wf_act_cine_move_camera";
    public const string FollowObject = "wf_act_cine_follow_object";
    public const string ZoomCamera = "wf_act_cine_zoom_camera";
    public const string CameraFx = "wf_act_cine_camera_fx";
    public const string ControlCamera = "wf_act_cine_control_camera";
    public const string UserWalkToFurni = "wf_act_user_walk_to_furni";
    public const string Darkness = "wf_act_cine_darkness";
    public const string Speech = "wf_act_cine_speech";
    public const string MoveFurniTowards = "wf_act_move_furni_towards";
    public const string SpeechVisibility = "wf_act_set_speech_visibility";
    public const string GiveUserEffect = "wf_act_give_user_effect";
    public const string GiveUserEffectSandbox = "wf_act_give_user_effect_sandbox";
    public const string PlayTraxSound = "wf_act_play_trax_sound";
    public const string CloseSpeech = "wf_act_cine_close_speech";
    public const string CameraControlled = "wf_cnd_cine_camera_controlled";
    public const string NoCameraControl = "wf_cnd_cine_no_camera_control";
    public const string UserHasEffect = "wf_cnd_user_has_effect";
    public const string NotUserHasEffect = "wf_cnd_not_user_has_effect";
    public const string SkipCameraTrigger = "wf_trg_cine_skip_camera";

    public const string InvalidColour = "wiredfurni.error.speech_visibility.invalid_color";
    public const string InvalidEffect = "wiredfurni.error.user_effect.invalid_effect";
    public const string RequireFxFurni = "wiredfurni.error.user_effect.require_fx_furni";
    public const string InvalidSandboxEffect = "wiredfurni.error.user_effect.invalid_sandbox_effect";
    public const string InvalidTraxConfiguration = "wiredfurni.error.trax_sound.invalid_configuration";
    public const string TraxPackNotInRoom = "wiredfurni.error.trax_sound.pack_not_in_room";
    public const string TooManyNewlines = "wiredfurni.error.too_many_newlines";

    /// <summary>A speech text keeps at most this many characters and lines.</summary>
    public const int MaxSpeechText = 400;
    public const int MaxSpeechLines = 8;

    /// <summary>The object categories of a cinematic operation: floor furni, wall furni and avatars (users, bots and pets by room index).</summary>
    public const int FloorFurniCategory = 10;
    public const int WallFurniCategory = 20;
    public const int AvatarCategory = 100;

    /// <summary>The colours of the speech indicator, by the index the editor saves.</summary>
    public static readonly ImmutableArray<int> IndicatorColours = [0x64B5F6, 0x66CDAA, 0xF3C447, 0xB39DDB, 0xEF8F8F, 0xF3A261, 0xDD88BC, 0x4FCBD3, 0xE5E9EF];

    public static readonly ImmutableArray<string> Actions = [StopCamera, CameraShake, MoveCamera, FollowObject, ZoomCamera, CameraFx, ControlCamera,
        UserWalkToFurni, Darkness, Speech, MoveFurniTowards, SpeechVisibility, GiveUserEffect, GiveUserEffectSandbox, PlayTraxSound, CloseSpeech];

    public static readonly ImmutableArray<string> Conditions = [CameraControlled, NoCameraControl, UserHasEffect, NotUserHasEffect];

    public static bool IsAction(string name) => Actions.Contains(name);

    public static bool IsCondition(string name) => Conditions.Contains(name);

    public static bool IsBox(string name) => IsAction(name) || IsCondition(name) || name == SkipCameraTrigger;

    /// <summary>The effects the Give User Effect editor and the has-effect conditions offer. 0 is "None".</summary>
    public static readonly ImmutableArray<int> OfferedEffects = [0, 218, 12, 11, 53, 163];

    /// <summary>The Trax sample of a pack and a sample index 1 to 9, or 0 for a pack or index Habbo does not have.</summary>
    public static int TraxSampleId(int pack, int index) => index is < 1 or > 9 ? 0 : pack switch
    {
        >= 1 and <= 72 => (pack - 1) * 9 + index,
        80 => 736 + index,
        81 => 745 + index,
        _ => 0
    };

    /// <summary>True for a Trax pack the editor offers: 1 to 72, 80 and 81.</summary>
    public static bool IsTraxPack(int pack) => pack is >= 1 and <= 72 or 80 or 81;

    /// <summary>The pack of a Trax pack furni (sound_set_&lt;pack&gt;), or 0.</summary>
    public static int TraxPackOf(string itemName) =>
        itemName.StartsWith("sound_set_", StringComparison.Ordinal) && int.TryParse(itemName.AsSpan(10), out var pack) && IsTraxPack(pack) ? pack : 0;

    /// <summary>The Habbo error key a save is refused with, or null.</summary>
    public static string? SaveRefusal(string name, WiredNativeEditorConfiguration native)
    {
        var p = native.OwnedIntParams;

        switch (name) {
            case SpeechVisibility when p.Length == 1:
                return p[0] >= 0 && p[0] < IndicatorColours.Length ? null : InvalidColour;
            case GiveUserEffect or UserHasEffect or NotUserHasEffect when p.Length == 2:
                if (p[1] == 1) {
                    var picked = native.FurniSourceTypes.IsDefaultOrEmpty || native.FurniSourceTypes[0] == WiredSources.Selected;

                    return picked && native.PrimaryItems.IsDefaultOrEmpty ? RequireFxFurni : null;
                }

                return OfferedEffects.Contains(p[0]) ? null : InvalidEffect;
            case GiveUserEffectSandbox when p.Length == 1:
                return p[0] >= 0 ? null : InvalidSandboxEffect;
            case PlayTraxSound when p.Length == 6:
                return IsTraxPack(p[0]) && p[4] is 0 or 1 && p[5] is 0 or 1 ? null : InvalidTraxConfiguration;
            case Speech:
                return native.Text.Count(c => c == '\n') >= MaxSpeechLines ? TooManyNewlines : null;
            default:
                return null;
        }
    }

    // The boxes Habbo stores in a normal form: odd values are clamped or reset, a wrong int count gives the defaults and a text the
    // box does not read is dropped.
    private static readonly ImmutableHashSet<string> Normalized = [ControlCamera, StopCamera, CameraShake, MoveCamera, FollowObject, ZoomCamera,
        CameraFx, Darkness, Speech, CloseSpeech, UserWalkToFurni, PlayTraxSound, CameraControlled, NoCameraControl, SkipCameraTrigger];

    /// <summary>True for a camera effect type that may stay active (duration 0): Poison, Dizzy, Low health and Blur.</summary>
    public static bool FxCanStay(int type) => type is 1 or 2 or 6 or 9;

    /// <summary>The save in the form Habbo stores it.</summary>
    public static WiredNativeEditorConfiguration Normalize(string name, WiredNativeEditorConfiguration native, WiredNativeEditorMetadata metadata)
    {
        if (!Normalized.Contains(name)) {
            return native;
        }

        var defaults = metadata.OwnedDefaults;
        int[] v = native.OwnedIntParams.IsDefault || native.OwnedIntParams.Length != defaults.Length ? [.. defaults] : [.. native.OwnedIntParams];
        static int B(int value) => value != 0 ? 1 : 0;
        static int Pick(int value, int low, int high, int fallback) => value >= low && value <= high ? value : fallback;
        static int Target(int value) => value is 0 or 1 or -10 or -20 ? value : 0;

        switch (name) {
            case ControlCamera:
                v = [B(v[0]), B(v[1]), B(v[2]), Math.Clamp(v[3], 50, 1600), Math.Clamp(v[4], 0, 20000), B(v[5]), B(v[6]), B(v[7]), B(v[8]), B(v[9])];
                // The chat bar stays enabled only while the speech cards stay.
                v[1] = v[7] == 1 ? v[1] : 0;
                break;
            case StopCamera:
                v = [Math.Clamp(v[0], 0, 20000), B(v[1])];
                break;
            case CameraShake:
                v = [Math.Clamp(v[0], 0, 60000), Math.Clamp(v[1], 1, 20)];
                break;
            case MoveCamera:
                v = [Math.Clamp(v[0], 100, 20000), Pick(v[1], 1, 4, 1), B(v[2])];
                break;
            case FollowObject or CloseSpeech:
                v = [B(v[0])];
                break;
            case ZoomCamera:
                v = [Math.Clamp(v[0], 0, 20000), Math.Clamp(v[1], 50, 1600)];
                break;
            case CameraFx:
                var type = v[0] is >= 0 and <= 9 and not 7 ? v[0] : 0;
                v = [type, v[1] == 0 && FxCanStay(type) ? 0 : Math.Clamp(v[1], 1000, 60000), Math.Clamp(v[2], 0, 100), B(v[3])];
                break;
            case Darkness:
                v = [Pick(v[0], 0, 1, 0), B(v[1]), Math.Clamp(v[2], 0, 100), Target(v[3]), B(v[4]), Math.Clamp(v[5], 1, 25), Target(v[6]),
                    Pick(v[7], 0, 3, 0), Pick(v[8], 0, 2, 0), Pick(v[9], 0, 1, 0), B(v[10])];
                break;
            case Speech:
                v = [B(v[0]), B(v[1]), Math.Clamp(v[2], 1000, 60000), B(v[3]), B(v[4]), Math.Clamp(v[5], 0, 60000), Pick(v[6], 0, 20, 0), B(v[7]),
                    v[8], Target(v[9]), v[10] == 1 ? 1 : 0, v[11] & 31];
                break;
            case PlayTraxSound:
                v = [v[0], B(v[1]), Math.Clamp(v[2], 1, 9), Target(v[3]), v[4], v[5]];
                break;
        }

        var text = name == Speech ? native.Text.Length > MaxSpeechText ? native.Text[..MaxSpeechText] : native.Text : "";
        var slots = metadata.VariableDefaults.IsDefault ? 0 : metadata.VariableDefaults.Length;
        var ids = native.VariableIds.IsDefault ? [] : native.VariableIds;
        ImmutableArray<string> variables = [.. Enumerable.Range(0, slots).Select(slot =>
            slot < ids.Length && !Variables.WiredVariableAbsent.Is(ids[slot]) ? ids[slot] : Variables.WiredVariableAbsent.WireId)];

        return native with { OwnedIntParams = [.. v], Text = text, VariableIds = variables };
    }
}
