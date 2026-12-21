using System.Collections.Immutable;

namespace Plus.HabboHotel.Items.Wired.Cinematic;

/// <summary>One operation of the CinematicWired packet: the box code, its finished numbers and, for speech (80), the text.</summary>
public sealed record CinematicWiredOperation(int Code, ImmutableArray<int> Params, string? Text = null)
{
    public const int SpeechCode = 80;
}
