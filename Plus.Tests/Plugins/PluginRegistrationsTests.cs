using System.Text.Json;
using Plus.HabboHotel.Items.Wired.Configuration;
using Plus.Plugin.Protocol;
using Plus.Plugins;
using Xunit;

namespace Plus.Tests.Plugins;

public sealed class PluginRegistrationsTests : IDisposable
{
    private static int _next;
    private readonly string _plugin = $"treg{Interlocked.Increment(ref _next)}";
    private readonly MemoryPluginRegistrationStore _store = new();

    private static readonly WiredFieldSpec Points = new(WiredFieldKind.Number, "Points", 0, 1, 100, 5, []);

    [Fact]
    public void EachBoxWithItsOwnEditorGetsTheNextFreeCodeOfItsCodeSpace()
    {
        var registrations = new PluginRegistrations(_store);

        var (outcomes, added) = registrations.Register(_plugin, [Box("a", WiredBoxKind.Effect), Box("b", WiredBoxKind.Effect), Box("c", WiredBoxKind.Condition), Box("d", WiredBoxKind.Trigger)]);

        Assert.All(outcomes, outcome => Assert.True(outcome.Accepted, outcome.Error));
        Assert.Equal(["20000", "20001", "20000", "20000"], outcomes.Select(outcome => outcome.Value));
        Assert.Equal([Name("a"), Name("b"), Name("c"), Name("d")], added);
        Assert.True(WiredBoxRegistry.TryGetPlugin(Name("b"), out var descriptor));
        Assert.Equal((WiredBoxCategory.Action, 20001, _plugin), (descriptor.Category, descriptor.EditorCode, descriptor.PluginId));
    }

    [Fact]
    public void ABoxKeepsItsCodeAcrossRegistrationsAndRestarts()
    {
        new PluginRegistrations(_store).Register(_plugin, [Box("a", WiredBoxKind.Effect), Box("b", WiredBoxKind.Effect)]);
        WiredBoxRegistry.RemovePlugin(Name("a"));
        WiredBoxRegistry.RemovePlugin(Name("b"));

        Assert.Equal(2, PluginRegistrations.Fill(_store.Load()));
        Assert.True(WiredBoxRegistry.TryGetPlugin(Name("b"), out var restored));
        Assert.Equal(20001, restored.EditorCode);

        var (outcomes, added) = new PluginRegistrations(_store).Register(_plugin, [Box("b", WiredBoxKind.Effect), Box("e", WiredBoxKind.Effect)]);

        Assert.Equal(["20001", "20002"], outcomes.Select(outcome => outcome.Value));
        Assert.Equal([Name("e")], added);
        Assert.True(WiredBoxRegistry.TryGetPlugin(Name("a"), out _));
    }

    [Fact]
    public void ABorrowedEditorUsesTheCodeOfTheBuiltInBoxAndAFormLaterGetsACodeOfItsOwn()
    {
        var registrations = new PluginRegistrations(_store);

        var borrowed = registrations.Register(_plugin, [Box("a", WiredBoxKind.Effect) with { Way = WiredEditorWay.Existing, Editor = "wf_act_teleport_to", Fields = [] }]).Outcomes;
        var form = registrations.Register(_plugin, [Box("a", WiredBoxKind.Effect)]).Outcomes;

        Assert.Equal(("8", "20000"), (Assert.Single(borrowed).Value, Assert.Single(form).Value));
    }

    [Fact]
    public void TheRowKeepsTheBoxWithItsDefinition()
    {
        new PluginRegistrations(_store).Register(_plugin, [Box("a", WiredBoxKind.Condition)]);

        var row = Assert.Single(_store.Load());
        Assert.Equal((Name("a"), _plugin, "condition", 2, 20000), (row.Name, row.PluginId, row.Kind, row.EditorWay, row.EditorCode));
        Assert.Contains("Points", JsonDocument.Parse(row.Definition).RootElement.GetRawText());
    }

    public static TheoryData<string> Refused() =>
    [
        "foreign name", "uppercase name", "kind changed", "borrowed editor of another kind", "editor that cannot be borrowed", "delay on a condition",
        "two boxes with one slot", "default outside the range", "match slot without a field", "client editor without a name", "two text fields",
        "unknown kind", "slot out of range", "too many picks", "delay on a trigger",
    ];

    [Theory]
    [MemberData(nameof(Refused))]
    public void ABoxThatBreaksARuleIsRefusedAndNotKept(string rule)
    {
        var registrations = new PluginRegistrations(_store);
        registrations.Register(_plugin, [Box("kept", WiredBoxKind.Effect)]);
        var box = rule switch
        {
            "foreign name" => Box("a", WiredBoxKind.Effect) with { Name = "other_a" },
            "uppercase name" => Box("a", WiredBoxKind.Effect) with { Name = _plugin + "_A" },
            "kind changed" => Box("kept", WiredBoxKind.Condition),
            "borrowed editor of another kind" => Box("a", WiredBoxKind.Condition) with { Way = WiredEditorWay.Existing, Editor = "wf_act_teleport_to", Fields = [] },
            "editor that cannot be borrowed" => Box("a", WiredBoxKind.Effect) with { Way = WiredEditorWay.Existing, Editor = "wf_act_match_to_sshot", Fields = [] },
            "delay on a condition" => Box("a", WiredBoxKind.Condition) with { Fields = [new(WiredFieldKind.Delay, "Delay", -1, 0, 0, 0, [])] },
            "two boxes with one slot" => Box("a", WiredBoxKind.Effect) with { Fields = [Points, Points] },
            "default outside the range" => Box("a", WiredBoxKind.Effect) with { Fields = [Points with { Default = 0 }] },
            "match slot without a field" => Box("a", WiredBoxKind.Trigger) with { MatchSlot = 3 },
            "client editor without a name" => Box("a", WiredBoxKind.Effect) with { Way = WiredEditorWay.Client, Editor = "" },
            "two text fields" => Box("a", WiredBoxKind.Effect) with { Fields = [Text, Text] },
            "unknown kind" => Box("a", WiredBoxKind.Effect) with { Fields = [new((WiredFieldKind)77, "X", 0, 0, 0, 0, [])] },
            "slot out of range" => Box("a", WiredBoxKind.Effect) with { Fields = [Points with { Slot = WiredLimits.LastSlot + 1 }] },
            "too many picks" => Box("a", WiredBoxKind.Effect) with { Fields = [new(WiredFieldKind.FurniPicker, "Furni", -1, 0, WiredLimits.MostPicks + 1, 0, [])] },
            _ => Box("a", WiredBoxKind.Trigger) with { Fields = [new(WiredFieldKind.Delay, "Delay", -1, 0, 0, 0, [])] },
        };

        var outcome = Assert.Single(registrations.Register(_plugin, [box]).Outcomes);

        Assert.False(outcome.Accepted);
        Assert.NotEmpty(outcome.Error);
        Assert.Equal([Name("kept")], _store.Load().Select(row => row.Name));
        Assert.Equal(WiredBoxCategory.Action, WiredBoxRegistry.Plugins[Name("kept")].Category);
    }

    [Fact]
    public void ForgetRemovesTheRowsAndTheBoxesOfOnePlugin()
    {
        var registrations = new PluginRegistrations(_store);
        registrations.Register(_plugin, [Box("a", WiredBoxKind.Effect), Box("b", WiredBoxKind.Trigger)]);

        Assert.Equal(2, registrations.Forget(_plugin));

        Assert.Empty(_store.Load());
        Assert.False(WiredBoxRegistry.TryGetPlugin(Name("a"), out _));
        Assert.DoesNotContain(registrations.Boxes, box => box.PluginId == _plugin);
    }

    [Fact]
    public void TheCodeOfAForgottenBoxIsNotGivenToANewBoxWhileTheHotelRuns()
    {
        var registrations = new PluginRegistrations(_store);
        var other = _plugin + "x";
        registrations.Register(_plugin, [Box("a", WiredBoxKind.Effect)]);
        registrations.Forget(_plugin);

        try {
            var outcome = Assert.Single(registrations.Register(other, [Box("b", WiredBoxKind.Effect) with { Name = $"{other}_b" }]).Outcomes);

            Assert.Equal("20001", outcome.Value);
        }
        finally {
            WiredBoxRegistry.RemovePlugin($"{other}_b");
        }
    }

    public void Dispose()
    {
        foreach (var name in WiredBoxRegistry.Plugins.Keys.Where(name => name.StartsWith(_plugin + "_", StringComparison.Ordinal)).ToList()) {
            WiredBoxRegistry.RemovePlugin(name);
        }
    }

    private static readonly WiredFieldSpec Text = new(WiredFieldKind.Text, "Text", -1, 0, 20, 0, []);

    private string Name(string box) => $"{_plugin}_{box}";

    private WiredBoxSpec Box(string box, WiredBoxKind kind) =>
        new(Name(box), kind, 0, (int)WiredNeeds.Actor, false, -1, WiredEditorWay.Form, "", [Points]);
}
