using System.Collections.Immutable;
using Plus.HabboHotel.Items.Wired.Modern.Actions;
using Plus.HabboHotel.Items.Wired.Speech;
using Plus.HabboHotel.Items.Wired.UserEffects;

namespace Plus.HabboHotel.Items.Wired.Configuration;

internal static partial class WiredNativeAuxiliaryEditor
{
    private static IEnumerable<KeyValuePair<string, Spec>> UserWired()
    {
        // [effect id, take the effect of the furni 0/1].
        yield return new(WiredUserEffectRules.Give, new(Sources([TargetFurni], [TargetUsers], [0, 0]) with { FurniDefaults = [WiredSources.Selected] }, n =>
            Shape(n, 2, 1, 1, 0) ? Roles(Draft(n, n.OwnedIntParams), [("effects", n.FurniSourceTypes[0])], [("users", n.UserSourceTypes[0])]) : null));

        // The same fields; the quantifier counts the users.
        foreach (var name in new[] { WiredUserEffectRules.Has, WiredUserEffectRules.HasNot }) {
            yield return new(name, new(Sources([TargetFurni], [TargetUsers], [0, 0]) with
            {
                FurniDefaults = [WiredSources.Selected],
                QuantifierType = 2,
                Invert = name == WiredUserEffectRules.HasNot
            }, n => Shape(n, 2, 1, 1, 0) && n.Quantifier is null or (>= 0 and <= 2)
                ? Roles(Draft(n, [.. n.OwnedIntParams, n.Quantifier ?? 0]), [("effects", n.FurniSourceTypes[0])], [("users", n.UserSourceTypes[0])]) : null));
        }

        // [target (0 furni, 1 user), tiles 1..100]; furni slot 0 moves, furni slot 1 or the user is the target.
        yield return new(WiredMoveTowards.Box, new(Sources([[0, 100, 101, 200, 201], [0, 100, 101, 200, 201]], [TargetUsers], [1, 1]) with
        {
            FurniDefaults = [WiredSources.Selected, WiredSources.Trigger]
        }, n => Shape(n, 2, 2, 1, 0)
            ? Roles(Draft(n, n.OwnedIntParams), [("movers", n.FurniSourceTypes[0]), ("targets", n.FurniSourceTypes[1])], [("users", n.UserSourceTypes[0])]) : null));

        // [indicator colour 0..8].
        yield return new(WiredSpeechVisibilityRules.Box, new(Sources([], [TargetUsers], [0]), n => Shape(n, 1, 0, 1, 0) && In(n.OwnedIntParams[0], 0, 8)
            ? Roles(Draft(n, n.OwnedIntParams), [], [("users", n.UserSourceTypes[0])]) : null));
    }
}
