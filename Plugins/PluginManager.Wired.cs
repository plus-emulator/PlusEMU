using System.Buffers;
using System.Collections.Immutable;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Plus.HabboHotel.Items.Wired.Configuration;
using Plus.HabboHotel.Items.Wired.Plugins;
using Plus.Plugin.Protocol;

namespace Plus.Plugins;

/// <summary>Wired boxes of plugins: their registration while a plugin starts, their live bindings, and the editor list for clients.</summary>
internal sealed partial class PluginManager : IWiredPluginLayer
{
    private const string WiredEditorList = "volt.wired";

    private volatile Dictionary<string, WiredBinding> _wiredBindings = new(StringComparer.OrdinalIgnoreCase);
    private (ImmutableDictionary<string, WiredBoxDescriptor>? Of, byte[] Json) _wiredList = (null, []);

    public bool TryWiredBinding(string box, out WiredBinding binding) => _wiredBindings.TryGetValue(box, out binding);

    /// <summary>Removes the kept Wired boxes, furni interactions and balls of a plugin that the owner has uninstalled. A plugin that runs keeps them.</summary>
    public string Forget(string pluginId)
    {
        if (_environment.Registrations is not { } registrations) {
            return "This hotel keeps no Wired boxes, interactions or balls of plugins.";
        }

        if (PurgeText(pluginId) is { } purge) {
            return purge;
        }

        if (Find(pluginId) is { State: PluginState.Active or PluginState.Starting or PluginState.Restarting }) {
            return $"The plugin '{pluginId}' runs. Disable it or take it out of the plugins folder first.";
        }

        var removed = registrations.Forget(pluginId);
        PublishWiredList();

        return $"Removed {removed} Wired boxes, interactions and balls of the plugin '{pluginId}'. "
            + "Their Wired furni load as unknown boxes and their interaction furni are plain furni from now on. Their balls keep the hotel's own numbers until the next start.";
    }

    /// <summary>Takes the Wired boxes of a plugin that starts. The boxes it serves are bound to it when it becomes active.</summary>
    private byte[] RegisterWired(Entry member, WiredBoxList list)
    {
        RegistrationOutcome[] outcomes;
        IReadOnlyList<string> added = [];

        if (member.State is not (PluginState.Starting or PluginState.Restarting)) {
            outcomes = [.. list.Boxes.Select(_ => new RegistrationOutcome(false, "A plugin can only register while it starts.", ""))];
        }
        else if (_environment.Registrations is not { } registrations) {
            outcomes = [.. list.Boxes.Select(_ => new RegistrationOutcome(false, "This hotel takes no Wired boxes from plugins.", ""))];
        }
        else {
            (outcomes, added) = registrations.Register(member.Manifest.Id, list.Boxes);

            lock (_lock) {
                for (var i = 0; i < outcomes.Length; i++) {
                    if (outcomes[i].Accepted) {
                        member.WiredThisRun[list.Boxes[i].Name] = list.Boxes[i].Handler;
                    }
                }
            }
        }

        if (added.Count > 0) {
            try {
                _environment.WiredBoxesAdded(added);
            }
            catch (Exception e) {
                _logger.LogError(e, "The furni of the new Wired boxes of plugin {Plugin} could not be made boxes", member.Manifest.Id);
            }
        }

        if (outcomes.Any(outcome => outcome.Accepted)) {
            PublishWiredList();
        }

        return WireCodec.Encode(new WiredBoxOutcomes(outcomes));
    }

    /// <summary>Fires a trigger for queue code of a plugin. A plugin may only fire triggers whose name starts with its id.</summary>
    private CallStatus FireWiredTrigger(Entry member, WiredTriggerFire fire) =>
        fire.Name.Length > member.Manifest.Id.Length + 1 && fire.Name.StartsWith(member.Manifest.Id + "_", StringComparison.Ordinal)
            ? _environment.FireWiredTrigger(fire.RoomId, fire.Name, fire.Avatar, fire.Furni, fire.Key)
            : CallStatus.Invalid;

    /// <summary>The boxes that active plugins serve now. Runs under the manager's lock.</summary>
    private static Dictionary<string, WiredBinding> WiredBindings(IEnumerable<Entry> running)
    {
        var bindings = new Dictionary<string, WiredBinding>(StringComparer.OrdinalIgnoreCase);

        foreach (var entry in running.Where(entry => entry.State == PluginState.Active)) {
            foreach (var (box, handler) in entry.Wired) {
                bindings[box] = new(entry.Manifest.Id, handler);
            }
        }

        return bindings;
    }

    /// <summary>Sends the editor list to every client that is online, after a box was added, changed or removed.</summary>
    private void PublishWiredList() => _ = Task.Run(() =>
    {
        try {
            lock (_listGate) {
                foreach (var playerId in _clientStates.Keys) {
                    SendWiredList(playerId);
                }
            }
        }
        catch (Exception e) {
            // This runs on a thread of the pool, where an error that nobody catches ends the emulator.
            _logger.LogError(e, "The list of plugin Wired editors could not be sent to the clients");
        }
    });

    /// <summary>Runs under the list gate, so every client gets the lists in the order in which they changed.</summary>
    private void SendWiredList(int playerId) => _environment.SendToClient(playerId, WiredEditorList, 0, WiredListJson());

    private byte[] WiredListJson()
    {
        var boxes = WiredBoxRegistry.Plugins;
        var cached = _wiredList;

        if (ReferenceEquals(cached.Of, boxes)) {
            return cached.Json;
        }

        var buffer = new ArrayBufferWriter<byte>();

        using (var json = new Utf8JsonWriter(buffer)) {
            json.WriteStartObject();
            json.WriteStartArray("editors");

            foreach (var box in boxes.Values.Select(descriptor => descriptor.Plugin!).Where(box => box.Way != WiredEditorWay.Existing)
                         .OrderBy(box => box.Name, StringComparer.Ordinal)) {
                WriteEditor(json, box);
            }

            json.WriteEndArray();
            json.WriteEndObject();
        }

        _wiredList = (boxes, buffer.WrittenSpan.ToArray());

        return _wiredList.Json;
    }

    private static void WriteEditor(Utf8JsonWriter json, WiredPluginDefinition box)
    {
        json.WriteStartObject();
        json.WriteString("kind", box.Category switch { WiredBoxCategory.Condition => "condition", WiredBoxCategory.Trigger => "trigger", _ => "effect" });
        json.WriteNumber("code", box.EditorCode);
        json.WriteString("plugin", box.PluginId);
        json.WriteString("box", box.Name);
        json.WriteNumber("way", (int)box.Way);

        if (box.Way == WiredEditorWay.Client) {
            json.WriteString("component", box.Editor);
        }

        json.WriteStartArray("fields");

        foreach (var field in box.Fields) {
            json.WriteStartObject();
            json.WriteString("type", field.Kind switch
            {
                WiredFieldKind.Number => "number",
                WiredFieldKind.Check => "check",
                WiredFieldKind.Choice => "choice",
                WiredFieldKind.Team => "team",
                WiredFieldKind.Text => "text",
                WiredFieldKind.FurniPicker => "furni",
                WiredFieldKind.AvatarSource => "userSource",
                WiredFieldKind.FurniSource => "furniSource",
                _ => "delay",
            });
            json.WriteString("label", field.Label);

            if (field.HasSlot) {
                json.WriteNumber("slot", field.Slot);
                json.WriteNumber("min", field.Min);
                json.WriteNumber("max", field.Max);
                json.WriteNumber("default", field.Default);
            }
            else if (field.Kind is WiredFieldKind.Text or WiredFieldKind.FurniPicker) {
                json.WriteNumber("max", field.Max);
            }

            if (field.Kind == WiredFieldKind.Choice) {
                json.WriteStartArray("options");

                foreach (var option in field.Options) {
                    json.WriteStringValue(option);
                }

                json.WriteEndArray();
            }

            json.WriteEndObject();
        }

        json.WriteEndArray();
        json.WriteEndObject();
    }
}
