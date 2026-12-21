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

    /// <summary>The effects the Give User Effect editor and the has-effect conditions offer, besides 0 (none).</summary>
    public static ImmutableArray<int> OfferedEffects => throw new NotImplementedException();

    /// <summary>The Trax sample of a pack and a sample index 1 to 9, or 0 for a pack or index Habbo does not have.</summary>
    public static int TraxSampleId(int pack, int index) => throw new NotImplementedException();

    /// <summary>True for a Trax pack the editor offers: 1 to 72, 80 and 81.</summary>
    public static bool IsTraxPack(int pack) => throw new NotImplementedException();

    /// <summary>The Habbo error key a save is refused with, or null.</summary>
    public static string? SaveRefusal(string name, WiredNativeEditorConfiguration native) => throw new NotImplementedException();
}
