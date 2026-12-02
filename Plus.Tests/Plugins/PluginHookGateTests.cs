using System.Runtime.CompilerServices;
using Plus.HabboHotel.Items.Wired.Configuration;
using Plus.HabboHotel.Items.Wired.Plugins;
using Plus.HabboHotel.Rooms;
using Plus.Plugin.Protocol;
using Plus.Plugins;
using Xunit;

namespace Plus.Tests.Plugins;

public sealed class PluginHookGateTests
{
    private static readonly WiredPluginDefinition Effect = new("wirer_move", "wirer", WiredBoxCategory.Action, 20000);
    private static readonly WiredPluginDefinition Condition = new("wirer_check", "wirer", WiredBoxCategory.Condition, 20000);
    private static readonly WiredHookRequest Request = new(15, [1, 2], "", [], 0, "Plugin", "", 0, 0, "wirer_ping", 0, [], [], [], [], [], [], false, []);

    [Fact]
    public void ABoxWithoutAPluginThatServesItIsSkippedWithoutAQuestion()
    {
        var layer = new RecordingLayer();

        Assert.Equal(PluginHookOutcome.NotRunning, new PluginHookGate(layer).Ask(Room(15), Effect, Request, out _));
        Assert.Empty(layer.Asked);
    }

    [Theory]
    [InlineData(WiredBoxCategory.Action, (int)PluginHookType.WiredEffect)]
    [InlineData(WiredBoxCategory.Condition, (int)PluginHookType.WiredCondition)]
    public void TheQuestionGoesToTheBoundPluginAndIsChargedToTheRoom(WiredBoxCategory category, int type)
    {
        var layer = new RecordingLayer { Answer = WireCodec.Encode(new WiredHookAnswer([1], [])) };
        layer.Bindings["wirer_move"] = new("wirer", 3);

        var outcome = new PluginHookGate(layer).Ask(Room(15), Effect with { Category = category }, Request, out var answer);

        Assert.Equal(PluginHookOutcome.Answered, outcome);
        Assert.Equal([1], answer.Passes);
        var asked = Assert.Single(layer.Asked);
        Assert.Equal(("wirer", (ushort)type, (ushort)3, HookScope.Room(15)), (asked.Plugin, asked.Type, asked.Handler, asked.Scope));
        Assert.Equal(Request.Numbers, WireCodec.Decode<WiredHookRequest>(asked.Payload).Numbers);
    }

    [Theory]
    [InlineData((int)HookOutcome.NoAnswer, (int)PluginHookOutcome.NoAnswer)]
    [InlineData((int)HookOutcome.NotRunning, (int)PluginHookOutcome.NotRunning)]
    public void AQuestionWithoutAnAnswerIsSkipped(int given, int expected)
    {
        var layer = new RecordingLayer { Outcome = (HookOutcome)given };
        layer.Bindings["wirer_check"] = new("wirer", 0);

        Assert.Equal((PluginHookOutcome)expected, new PluginHookGate(layer).Ask(Room(15), Condition, Request, out _));
        Assert.Empty(layer.Ended);
    }

    [Fact]
    public void AnAnswerThatCannotBeReadEndsThePluginProcessAndIsSkipped()
    {
        var layer = new RecordingLayer { Answer = [1, 2, 3] };
        layer.Bindings["wirer_check"] = new("wirer", 0);

        Assert.Equal(PluginHookOutcome.NoAnswer, new PluginHookGate(layer).Ask(Room(15), Condition, Request, out _));
        Assert.Equal("wirer", Assert.Single(layer.Ended));
    }

    private static Room Room(uint id)
    {
        var room = (Room)RuntimeHelpers.GetUninitializedObject(typeof(Room));
        room.Id = id;

        return room;
    }

    private sealed class RecordingLayer : IWiredPluginLayer
    {
        public Dictionary<string, WiredBinding> Bindings { get; } = new();
        public List<(string Plugin, ushort Type, ushort Handler, HookScope Scope, byte[] Payload)> Asked { get; } = [];
        public List<string> Ended { get; } = [];
        public HookOutcome Outcome { get; set; } = HookOutcome.Answered;
        public byte[] Answer { get; set; } = [];

        public bool TryWiredBinding(string box, out WiredBinding binding) => Bindings.TryGetValue(box, out binding);

        public HookOutcome Ask(string pluginId, ushort type, ReadOnlySpan<byte> payload, HookScope scope, out byte[] answer, ushort handler = 0)
        {
            Asked.Add((pluginId, type, handler, scope, payload.ToArray()));
            answer = Outcome == HookOutcome.Answered ? Answer : [];

            return Outcome;
        }

        public void EndProcessOf(string pluginId, string reason) => Ended.Add(pluginId);
    }
}
