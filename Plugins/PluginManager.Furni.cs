using Microsoft.Extensions.Logging;
using Plus.HabboHotel.Items.Plugins;
using Plus.HabboHotel.Items.Wired.Configuration;
using Plus.Plugin.Protocol;

namespace Plus.Plugins;

/// <summary>Furni interactions, balls and furniture rows of plugins.</summary>
internal sealed partial class PluginManager
{
    private const string OnlyWhileStarting = "A plugin can only register while it starts.";

    private volatile Dictionary<string, WiredBinding> _furniBindings = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>False when no running plugin serves the furni interaction.</summary>
    public bool TryFurniBinding(string interaction, out WiredBinding binding) => _furniBindings.TryGetValue(interaction, out binding);

    /// <summary>Takes the furni interactions, balls and furniture rows of a plugin that starts.</summary>
    private byte[] RegisterFurni(PluginInstallation plugin, Entry member, FurniRegistration registration)
    {
        RegistrationOutcome[] interactions;
        RegistrationOutcome[] balls;
        IReadOnlyList<string> added = [];
        var starting = member.State is PluginState.Starting or PluginState.Restarting;

        if (!starting) {
            (interactions, balls) = (Refuse(registration.Interactions.Length, OnlyWhileStarting), Refuse(registration.Balls.Length, OnlyWhileStarting));
        }
        else if (_environment.Registrations is not { } registrations) {
            const string none = "This hotel takes no furni interactions or balls from plugins.";
            (interactions, balls) = (Refuse(registration.Interactions.Length, none), Refuse(registration.Balls.Length, none));
        }
        else {
            (interactions, balls, added) = registrations.RegisterFurni(member.Manifest.Id, registration.Interactions, registration.Balls);

            lock (_lock) {
                for (var i = 0; i < interactions.Length; i++) {
                    if (interactions[i].Accepted) {
                        member.FurniThisRun[registration.Interactions[i].Name] = registration.Interactions[i].Handler;
                    }
                }
            }
        }

        if (added.Count > 0) {
            try {
                _environment.FurniAdded(added);
            }
            catch (Exception e) {
                _logger.LogError(e, "The furni of the new balls of plugin {Plugin} could not be made balls", member.Manifest.Id);
            }
        }

        var rows = registration.Rows.Select(row => starting ? AddRow(plugin, row) : new(false, OnlyWhileStarting, "")).ToArray();

        return WireCodec.Encode(new FurniRegistrationOutcomes(interactions, balls, rows));
    }

    /// <summary>Takes new numbers for the balls of a plugin, after a setting of the plugin changed.</summary>
    private byte[] TuneBalls(Entry member, BallList list)
    {
        var outcomes = _environment.Registrations is { } registrations
            ? registrations.TuneBalls(member.Manifest.Id, list.Balls)
            : Refuse(list.Balls.Length, "This hotel takes no balls from plugins.");

        return WireCodec.Encode(new WiredBoxOutcomes(outcomes));
    }

    /// <summary>Adds a furniture row of a plugin. A row of the hotel with the same item name stays as it is.</summary>
    private RegistrationOutcome AddRow(PluginInstallation plugin, FurniRowSpec row)
    {
        var pluginId = plugin.Id;

        if (RowRefusal(pluginId, row) is { } refusal) {
            return new(false, refusal, "");
        }

        RegistrationOutcome outcome;

        try {
            outcome = _environment.AddFurniRow(plugin, row);
        }
        catch (Exception e) {
            _logger.LogError(e, "The furniture row {Row} of plugin {Plugin} could not be added", row.ItemName, pluginId);

            return new(false, "The emulator could not store this row.", "");
        }

        if (outcome is { Accepted: true, Value: "added" }) {
            Audit(pluginId, $"added the furniture row {row.ItemName} for {row.InteractionName}");
        }

        return outcome;
    }

    private static string? RowRefusal(string pluginId, in FurniRowSpec row)
    {
        if (WiredBoxRegistry.PluginNameRefusal(pluginId, row.ItemName) is { } name) {
            return name.Replace("box name", "item name", StringComparison.Ordinal);
        }

        if (!Owns(pluginId, row.InteractionName)) {
            return "The row names an interaction, a ball or a Wired box that this plugin did not register.";
        }

        if (row.PublicName.Length > FurniLimits.LongestPublicName) {
            return $"A public name has at most {FurniLimits.LongestPublicName} characters.";
        }

        if (row.Kind > 1) {
            return "This kind of furni is not known.";
        }

        if (row.Kind == 1 && !PluginFurni.TryGetInteraction(row.InteractionName, out _)) {
            return "A Wired box and a ball are floor furni. Only a furni interaction can have a wall row.";
        }

        return row.Width is < 1 or > FurniLimits.LargestSide || row.Length is < 1 or > FurniLimits.LargestSide
            ? $"A furni is 1 to {FurniLimits.LargestSide} tiles wide and long."
            : null;
    }

    private static bool Owns(string pluginId, string name) =>
        WiredBoxRegistry.TryGetPlugin(name, out var box) && box.PluginId == pluginId
        || PluginFurni.TryGetInteraction(name, out var interaction) && interaction.PluginId == pluginId
        || PluginFurni.TryGetBall(name, out var ball) && ball.PluginId == pluginId;

    private static RegistrationOutcome[] Refuse(int count, string reason) => [.. Enumerable.Repeat(new RegistrationOutcome(false, reason, ""), count)];

    /// <summary>The furni interactions that active plugins serve now. Runs under the manager's lock.</summary>
    private static Dictionary<string, WiredBinding> FurniBindings(IEnumerable<Entry> running)
    {
        var bindings = new Dictionary<string, WiredBinding>(StringComparer.OrdinalIgnoreCase);

        foreach (var entry in running.Where(entry => entry.State == PluginState.Active)) {
            foreach (var (interaction, handler) in entry.Furni) {
                bindings[interaction] = new(entry.Manifest.Id, handler);
            }
        }

        return bindings;
    }
}
