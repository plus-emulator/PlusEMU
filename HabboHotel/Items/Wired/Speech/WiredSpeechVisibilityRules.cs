using Plus.HabboHotel.Items.Wired.Configuration;

namespace Plus.HabboHotel.Items.Wired.Speech;

/// <summary>The fixed rules of Set Speech Visibility: [indicator colour 0..8]. The box never waits.</summary>
public static class WiredSpeechVisibilityRules
{
    public const string Box = "wf_act_set_speech_visibility";
    public const string InvalidColor = "wiredfurni.error.speech_visibility.invalid_color";

    public static WiredNativeEditorConfiguration Normalize(WiredNativeEditorConfiguration native) =>
        native with { OwnedIntParams = [native.OwnedIntParams.ElementAtOrDefault(0)] };

    public static string? SaveRefusal(string name, WiredNativeEditorConfiguration native) =>
        name != Box ? null
        : native.Delay is not (null or 0) ? WiredConfigurationLimits.DelayKey
        : native.OwnedIntParams.ElementAtOrDefault(0) is < 0 or > 8 ? InvalidColor : null;
}
