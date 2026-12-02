using System.Text.Json;
using Plus.HabboHotel.Items.Plugins;
using Plus.HabboHotel.Items.Wired.Configuration;
using Plus.HabboHotel.Rooms.Games.Football;
using Plus.Plugin.Protocol;

namespace Plus.Plugins;

internal sealed partial class PluginRegistrations
{
    private const string InteractionKind = "interaction";
    private const string BallKind = "ball";

    /// <summary>
    /// Checks and keeps the furni interactions and balls of a plugin, and puts them in the furni table of plugins.
    /// Added has the names that are new.
    /// </summary>
    public (RegistrationOutcome[] Interactions, RegistrationOutcome[] Balls, IReadOnlyList<string> Added) RegisterFurni(string pluginId,
        IReadOnlyList<FurniInteractionSpec> interactions, IReadOnlyList<BallSpec> balls)
    {
        var interactionOutcomes = new RegistrationOutcome[interactions.Count];
        var ballOutcomes = new RegistrationOutcome[balls.Count];
        var added = new List<string>();

        lock (_gate) {
            var rows = store.Load().ToDictionary(row => row.Name, StringComparer.OrdinalIgnoreCase);
            var named = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (var i = 0; i < interactions.Count; i++) {
                var spec = interactions[i];
                var refusal = NameRefusal(pluginId, spec.Name, InteractionKind, rows, named) ?? StepsRefusal(spec);

                interactionOutcomes[i] = refusal != null
                    ? new(false, refusal, "")
                    : Keep(new PluginInteraction(spec.Name, pluginId, spec.Steps), spec.Name, pluginId, InteractionKind, rows, added);
            }

            for (var i = 0; i < balls.Count; i++) {
                var spec = balls[i];
                var refusal = NameRefusal(pluginId, spec.Name, BallKind, rows, named) ?? BallRefusal(spec);

                ballOutcomes[i] = refusal != null
                    ? new(false, refusal, "")
                    : Keep(new PluginBall(spec.Name, pluginId, Numbers(spec)), spec.Name, pluginId, BallKind, rows, added);
            }
        }

        return (interactionOutcomes, ballOutcomes, added);
    }

    /// <summary>New numbers for balls that the plugin registered before. Any other name is refused.</summary>
    public RegistrationOutcome[] TuneBalls(string pluginId, IReadOnlyList<BallSpec> balls)
    {
        var outcomes = new RegistrationOutcome[balls.Count];

        lock (_gate) {
            var rows = store.Load().ToDictionary(row => row.Name, StringComparer.OrdinalIgnoreCase);

            for (var i = 0; i < balls.Count; i++) {
                var spec = balls[i];

                if (!rows.TryGetValue(spec.Name, out var known) || known.Kind != BallKind || known.PluginId != pluginId) {
                    outcomes[i] = new(false, "The plugin has no ball with this name.", "");
                }
                else if (BallRefusal(spec) is { } refusal) {
                    outcomes[i] = new(false, refusal, "");
                }
                else {
                    outcomes[i] = Keep(new PluginBall(spec.Name, pluginId, Numbers(spec)), spec.Name, pluginId, BallKind, rows, []);
                }
            }
        }

        return outcomes;
    }

    /// <summary>Puts the interactions and balls in the rows in the furni table of plugins. Returns how many there were.</summary>
    private static int FillFurni(IReadOnlyList<PluginRegistrationRow> rows)
    {
        var filled = 0;

        foreach (var row in rows.Where(row => row.Kind is InteractionKind or BallKind)) {
            try {
                if (row.Kind == InteractionKind && JsonSerializer.Deserialize<PluginInteraction>(row.Definition) is { } interaction
                    && interaction.Name == row.Name && interaction.PluginId == row.PluginId) {
                    PluginFurni.Add(interaction);
                    filled++;
                }
                else if (row.Kind == BallKind && JsonSerializer.Deserialize<PluginBall>(row.Definition) is { Parameters: not null } ball
                         && ball.Name == row.Name && ball.PluginId == row.PluginId) {
                    PluginFurni.Add(ball);
                    filled++;
                }
            }
            catch (JsonException) {
                // A row that cannot be read is left out. Its furni are plain furni until the plugin registers the name again.
            }
        }

        return filled;
    }

    private static void ForgetFurni(string pluginId)
    {
        foreach (var name in PluginFurni.Interactions.Values.Where(interaction => interaction.PluginId == pluginId).Select(interaction => interaction.Name)
                     .Concat(PluginFurni.Balls.Values.Where(ball => ball.PluginId == pluginId).Select(ball => ball.Name)).ToList()) {
            PluginFurni.Remove(name);
        }
    }

    private RegistrationOutcome Keep<TEntry>(TEntry entry, string name, string pluginId, string kind, Dictionary<string, PluginRegistrationRow> rows, List<string> added)
    {
        var row = new PluginRegistrationRow(name, pluginId, kind, 0, 0, JsonSerializer.Serialize(entry));
        var isNew = !rows.ContainsKey(name);
        store.Save(row);
        rows[name] = row;

        switch (entry) {
            case PluginInteraction interaction:
                PluginFurni.Add(interaction);
                break;
            case PluginBall ball:
                PluginFurni.Add(ball);
                break;
        }

        if (isNew) {
            added.Add(name);
        }

        return new(true, "", "");
    }

    private static string? NameRefusal(string pluginId, string name, string kind, Dictionary<string, PluginRegistrationRow> rows, HashSet<string> named)
    {
        if (WiredBoxRegistry.PluginNameRefusal(pluginId, name) is { } refusal) {
            return refusal.Replace("A box name", "A name", StringComparison.Ordinal);
        }

        if (!named.Add(name)) {
            return "The plugin registers this name twice.";
        }

        return rows.TryGetValue(name, out var known) && (known.PluginId != pluginId || known.Kind != kind)
            ? "A name keeps its kind. The owner can remove the old one with 'plugins forget'."
            : null;
    }

    private static string? StepsRefusal(in FurniInteractionSpec spec)
    {
        if (spec.Steps == FurniHookStep.None || (spec.Steps & ~FurniHookStep.All) != 0) {
            return "An interaction implements at least one step, and only the known steps.";
        }

        return (spec.Needs & ~(int)WiredNeeds.All) != 0 ? "The interaction asks for a part of the room that is not known." : null;
    }

    private static string? BallRefusal(in BallSpec spec)
    {
        if (spec.KickPower is < 1 or > 20 || spec.DribblePower is < 1 or > 20) {
            return "A ball has a kick power and a dribble power from 1 to 20.";
        }

        if (spec.StepMilliseconds is < 60 or > 2000) {
            return "A ball waits from 60 to 2000 milliseconds between two moves.";
        }

        if (spec.States.Length > FurniLimits.MostStates || spec.States.Any(state => state.Length > WiredLimits.LongestState)) {
            return $"A ball has at most {FurniLimits.MostStates} states of at most {WiredLimits.LongestState} characters.";
        }

        if (spec.AvatarPass is < 0 or > 100 || spec.AvatarStop is < 0 or > 100 || spec.AvatarBounce is < 0 or > 100
            || spec.AvatarPass + spec.AvatarStop + spec.AvatarBounce == 0) {
            return "The weights at an avatar are from 0 to 100, and at least one is above 0.";
        }

        if (spec.MaxTurns is < 1 or > 8) {
            return "A ball turns around 1 to 8 times in one move.";
        }

        return spec.GoalFlashMilliseconds is < 0 or > 10_000 ? "A goal flashes for 0 to 10000 milliseconds." : null;
    }

    private static BallParameters Numbers(in BallSpec spec) => new()
    {
        KickPower = spec.KickPower,
        DribblePower = spec.DribblePower,
        StepMilliseconds = spec.StepMilliseconds,
        States = [.. spec.States],
        AvatarPass = spec.AvatarPass,
        AvatarStop = spec.AvatarStop,
        AvatarBounce = spec.AvatarBounce,
        MaxTurns = spec.MaxTurns,
        GoalFlashMilliseconds = spec.GoalFlashMilliseconds,
    };
}
