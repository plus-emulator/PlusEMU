using System.Text.Json;
using Plus.HabboHotel.Items.Wired.Configuration;
using Plus.Plugin.Protocol;
using Plus.Plugins;
using Xunit;

namespace Plus.Tests.Plugins;

public sealed class PluginWiredTests
{
    [Fact]
    public async Task ThePluginRegistersItsBoxesWithTheirEditors()
    {
        await using var harness = await new PluginHarness().Add("wirer").Started();
        await harness.WaitFor("wirer", PluginState.Active);

        Assert.True(WiredBoxRegistry.TryGetPlugin("wirer_move", out var move));
        Assert.Equal((WiredBoxCategory.Action, "wirer"), (move.Category, move.PluginId));
        Assert.True(WiredBoxRegistry.TryGetPlugin("wirer_check", out var check));
        Assert.Equal(WiredBoxCategory.Condition, check.Category);
        Assert.True(WiredBoxRegistry.TryGetPlugin("wirer_ping", out var ping));
        Assert.Equal(WiredBoxCategory.Trigger, ping.Category);
        Assert.True(WiredBoxRegistry.TryGetPlugin("wirer_move_else", out var otherwise));
        Assert.True(otherwise.Plugin!.Else);
        Assert.True(WiredBoxRegistry.TryGetPlugin("wirer_borrowed", out var borrowed));
        Assert.Equal(8, borrowed.EditorCode);
        Assert.True(WiredBoxRegistry.TryGetPlugin("wirer_client", out var client));
        Assert.Equal((WiredEditorWay.Client, "wirer.check"), (client.Plugin!.Way, client.Plugin.Editor));
        Assert.InRange(move.EditorCode, 20000, 29999);
        Assert.False(WiredBoxRegistry.TryGetPlugin("other_box", out _));
        Assert.Contains(harness.Hotel.Logs, line => line.Plugin == "wirer" && line.Message.Contains("other_box"));
        Assert.True(harness.Manager.TryWiredBinding("wirer_move", out var binding));
        Assert.Equal("wirer", binding.PluginId);
        Assert.Contains("wirer_move", harness.Hotel.WiredAdded);
    }

    [Fact]
    public async Task AStoppedPluginLosesItsBindingsAndKeepsItsBoxes()
    {
        await using var harness = await new PluginHarness().Add("wirer").Started();
        await harness.WaitFor("wirer", PluginState.Active);

        await harness.Manager.DisableAsync("wirer");

        Assert.False(harness.Manager.TryWiredBinding("wirer_move", out _));
        Assert.True(WiredBoxRegistry.TryGetPlugin("wirer_move", out _));
        Assert.Contains(harness.Hotel.Registrations!.Boxes, box => box.Name == "wirer_move");

        await harness.Manager.EnableAsync("wirer");
        await harness.WaitFor("wirer", PluginState.Active);

        Assert.True(harness.Manager.TryWiredBinding("wirer_move", out _));
    }

    [Fact]
    public async Task TheExamplePluginsLoadAndRegisterTheirBoxes()
    {
        await using var harness = await new PluginHarness().Add("collision").Add("teamwired").Started();
        await harness.WaitFor("collision", PluginState.Active);
        await harness.WaitFor("teamwired", PluginState.Active);

        foreach (var (name, category) in new[]
                 {
                     ("collision_avatars_meet", WiredBoxCategory.Trigger), ("collision_actor_near_avatar", WiredBoxCategory.Condition),
                     ("collision_hit_picked", WiredBoxCategory.Action), ("teamwired_join_team", WiredBoxCategory.Action),
                     ("teamwired_actor_in_team", WiredBoxCategory.Condition), ("teamwired_add_score", WiredBoxCategory.Action),
                     ("teamwired_teleport_team", WiredBoxCategory.Action),
                 }) {
            Assert.True(WiredBoxRegistry.TryGetPlugin(name, out var descriptor), name);
            Assert.Equal(category, descriptor.Category);
            Assert.True(harness.Manager.TryWiredBinding(name, out _), name);
        }

        Assert.True(WiredBoxRegistry.TryGetPlugin("collision_avatars_meet", out var meet));
        Assert.Equal(0, meet.Plugin!.MatchSlot);
    }

    [Fact]
    public async Task AClientGetsTheListOfPluginEditorsAfterTheLogin()
    {
        await using var harness = await new PluginHarness().Add("wirer").Started();
        await harness.WaitFor("wirer", PluginState.Active);

        harness.Manager.ClientLoggedIn(42);

        var list = harness.Hotel.ClientSends.Last(sent => sent.PlayerId == 42 && sent.Name == "volt.wired");
        var editors = JsonDocument.Parse(list.Body).RootElement.GetProperty("editors").EnumerateArray().ToList();
        var move = editors.Single(editor => editor.GetProperty("box").GetString() == "wirer_move");
        Assert.True(WiredBoxRegistry.TryGetPlugin("wirer_move", out var descriptor));
        Assert.Equal(("effect", descriptor.EditorCode, "wirer", 2), (move.GetProperty("kind").GetString(), move.GetProperty("code").GetInt32(),
            move.GetProperty("plugin").GetString(), move.GetProperty("way").GetInt32()));
        var fields = move.GetProperty("fields").EnumerateArray().ToList();
        Assert.Equal(["number", "number", "delay"], fields.Select(field => field.GetProperty("type").GetString()));
        Assert.Equal(63, fields[0].GetProperty("max").GetInt32());
        var client = editors.Single(editor => editor.GetProperty("box").GetString() == "wirer_client");
        Assert.Equal("wirer.check", client.GetProperty("component").GetString());
        Assert.DoesNotContain(editors, editor => editor.GetProperty("box").GetString() == "wirer_borrowed");
    }

    [Fact]
    public async Task ForgetRemovesOnlyTheBoxesOfAPluginThatDoesNotRun()
    {
        await using var harness = await new PluginHarness().Add("wirer").Started();
        await harness.WaitFor("wirer", PluginState.Active);
        var gone = $"gone{Environment.TickCount64 % 100000}";
        harness.Hotel.Registrations!.Register(gone, [new($"{gone}_box", WiredBoxKind.Effect, 0, 0, false, -1, WiredEditorWay.Form, "", [])]);

        var refused = await PluginConsole.RunAsync(harness.Manager, ["forget", "wirer"], staff: false);
        var removed = await PluginConsole.RunAsync(harness.Manager, ["forget", gone], staff: false);
        var staff = await PluginConsole.RunAsync(harness.Manager, ["forget", gone], staff: true);

        Assert.True(WiredBoxRegistry.TryGetPlugin("wirer_move", out _), Assert.Single(refused));
        Assert.False(WiredBoxRegistry.TryGetPlugin($"{gone}_box", out _));
        Assert.Contains("1", Assert.Single(removed));
        Assert.Equal("Use the server console for this.", Assert.Single(staff));
    }

    [Fact]
    public async Task QueueCodeFiresATriggerOfItsOwnInALoadedRoom()
    {
        var launcher = new FakeLauncher();
        await using var harness = await new PluginHarness(launcher: launcher).Add("echo").Started();
        await harness.WaitFor("echo", PluginState.Active);

        var fired = await launcher.Current.CallAsync(0, CallKind.WiredFireTrigger, WireCodec.Encode(new WiredTriggerFire(15, "echo_ping", 3, 0, 9)));
        var foreign = await launcher.Current.CallAsync(0, CallKind.WiredFireTrigger, WireCodec.Encode(new WiredTriggerFire(15, "other_ping", 3, 0, 9)));
        var elsewhere = await launcher.Current.CallAsync(0, CallKind.WiredFireTrigger, WireCodec.Encode(new WiredTriggerFire(99, "echo_ping", 3, 0, 9)));

        Assert.Equal((CallStatus.Ok, CallStatus.Invalid, CallStatus.NotFound), (fired.Status, foreign.Status, elsewhere.Status));
        Assert.Equal((15, "echo_ping", 3, 0, 9), Assert.Single(harness.Hotel.FiredTriggers));
    }

    [Fact]
    public async Task APluginCanRegisterBoxesOnlyWhileItStarts()
    {
        var launcher = new FakeLauncher();
        await using var harness = await new PluginHarness(launcher: launcher).Add("echo").Started();
        await harness.WaitFor("echo", PluginState.Active);

        var late = await launcher.Current.CallAsync(0, CallKind.WiredRegister,
            WireCodec.Encode(new WiredBoxList([new("echo_late", WiredBoxKind.Effect, 0, 0, false, -1, WiredEditorWay.Form, "", [])])));

        var outcome = Assert.Single(WireCodec.Decode<WiredBoxOutcomes>(late.Body).Outcomes);
        Assert.False(outcome.Accepted);
        Assert.False(WiredBoxRegistry.TryGetPlugin("echo_late", out _));
    }

    [Fact]
    public void AnEffectRunsOnceForEachAvatarOfItsAvatarSource()
    {
        var boxes = Plus.PluginHost.WiredBoxes.Find([typeof(EachAvatar)], _ => { });
        var services = new ServiceList(new EachAvatar());
        WiredAvatar Avatar(int id) => new(id, 0, $"bot{id}", 0, 0, 0, 0, 0, 0, 0, true);
        var request = new WiredHookRequest(15, [], "", [], 0, "plugin_trigger", "", 0, 0, "", 0, [Avatar(1), Avatar(2)], [], [], [], [], [], false, []);

        var (status, body) = boxes.Answer(services, PluginHookType.WiredEffect, 0, WireCodec.Encode(request));

        Assert.Equal(HookStatus.Answered, status);
        Assert.Equal([1, 2], WireCodec.Decode<WiredHookAnswer>(body).Actions.Select(action => action.Avatar));
    }

    [Plus.Plugin.WiredEffect("teach_hand", Needs = Plus.Plugin.HookContext.Actor)]
    private sealed class EachAvatar : Plus.Plugin.IWiredEffect
    {
        public void Run(Plus.Plugin.WiredHook hook, Plus.Plugin.RoomActions actions)
        {
            if (hook.Actor is { } actor) {
                actions.HandItem(actor.Id, 7);
            }
        }
    }

    private sealed class ServiceList(object service) : IServiceProvider
    {
        public object? GetService(Type type) => type.IsInstanceOfType(service) ? service : null;
    }
}
