using System.Collections.Immutable;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.Wired.Configuration;
using Plus.HabboHotel.Items.Wired.Plugins;
using Plus.Plugin.Protocol;
using Xunit;

namespace Plus.Tests;

public sealed class WiredPluginEditorTests : IDisposable
{
    private static int _next;
    private readonly List<string> _names = [];

    private static readonly ImmutableArray<WiredPluginField> FormFields =
    [
        new(WiredFieldKind.Number, "Points", 0, 1, 100, 5),
        new(WiredFieldKind.Check, "Loud", 1, 0, 1, 1),
        new(WiredFieldKind.Choice, "Way", 2, 0, 2, 0) { Options = ["a", "b", "c"] },
        new(WiredFieldKind.Team, "Team", 3, 1, 4, 1),
        new(WiredFieldKind.Text, "Text", Max: 10),
        new(WiredFieldKind.FurniPicker, "Furni", Max: 3),
        new(WiredFieldKind.AvatarSource, "Who"),
        new(WiredFieldKind.Delay, "Delay"),
    ];

    [Fact]
    public void AFormSaveMapsItsFieldsOntoTheSettingsOfTheBox()
    {
        var descriptor = Register(WiredBoxCategory.Action, FormFields);
        var native = Native(descriptor, [7, 0, 2, 4], "hi", [11, 12], users: [200], delay: 3);

        Assert.True(WiredNativeEditorProjection.TryCompile(9, descriptor, native, out var runtime));

        Assert.Equal([7, 0, 2, 4], runtime.IntParams.ToArray());
        Assert.Equal(("hi", 3), (runtime.Text, runtime.Delay));
        Assert.Equal([11u, 12u], runtime.SelectedItems.ToArray());
        Assert.Equal(100, runtime.FurniSources["items"]);
        Assert.Equal(200, runtime.UserSources["users"]);
        Assert.True(WiredNativeEditorProjection.IsBound(9, descriptor, runtime));
    }

    [Theory]
    [InlineData("code")]
    [InlineData("range")]
    [InlineData("slots")]
    [InlineData("text")]
    [InlineData("picks")]
    [InlineData("source")]
    [InlineData("delay")]
    [InlineData("wall")]
    public void AFormSaveThatDoesNotFitItsFieldsIsRefused(string broken)
    {
        var descriptor = Register(WiredBoxCategory.Action, FormFields);
        var native = Native(descriptor, [7, 0, 2, 4], "hi", [11], users: [0], delay: 0);
        native = broken switch
        {
            "code" => native with { NativeCode = descriptor.EditorCode + 1 },
            "range" => native with { OwnedIntParams = [101, 0, 2, 4] },
            "slots" => native with { OwnedIntParams = [7, 0, 2] },
            "text" => native with { Text = new string('x', 11) },
            "picks" => native with { PrimaryItems = [Pick(1), Pick(2), Pick(3), Pick(4)] },
            "source" => native with { UserSourceTypes = [100] },
            "delay" => native with { Delay = WiredConfigurationLimits.EditorDelayPulses + 1 },
            _ => native with { PrimaryItems = [new(5, true)] },
        };

        Assert.False(WiredNativeEditorProjection.TryCompile(9, descriptor, native, out _));
    }

    /// <summary>A stack with the click trigger or the bot trigger offers its avatar as a source, as for the boxes of the hotel. A plugin box with an avatar source takes it.</summary>
    [Theory]
    [InlineData(WiredSources.ClickedUser)]
    [InlineData(WiredSources.ReachedUser)]
    public void AFormSaveTakesTheAvatarSourceOfTheTriggerOfTheStack(int source)
    {
        var descriptor = Register(WiredBoxCategory.Action, FormFields);
        var native = Native(descriptor, [7, 0, 2, 4], "hi", [11], users: [source], delay: 0);

        Assert.True(WiredNativeEditorProjection.TryCompile(9, descriptor, native, out var runtime));
        Assert.Equal(source, runtime.UserSources["users"]);
        Assert.True(WiredNativeEditorProjection.TryProject(BoxItem(9, descriptor), descriptor, runtime, out var again));
        Assert.Equal([source], again.UserSourceTypes.ToArray());
    }

    [Fact]
    public void ABoxWithoutADelayOrATextFieldTakesNeither()
    {
        var descriptor = Register(WiredBoxCategory.Action, [new(WiredFieldKind.Number, "N", 0, 0, 9, 0)]);

        Assert.True(WiredNativeEditorProjection.TryCompile(9, descriptor, Native(descriptor, [1]), out _));
        Assert.False(WiredNativeEditorProjection.TryCompile(9, descriptor, Native(descriptor, [1], delay: 2), out _));
        Assert.False(WiredNativeEditorProjection.TryCompile(9, descriptor, Native(descriptor, [1], text: "x"), out _));
    }

    [Fact]
    public void AStoredRowIsMatchedByNameAndGetsTheCurrentCode()
    {
        var descriptor = Register(WiredBoxCategory.Condition, [new(WiredFieldKind.Number, "N", 0, 0, 9, 0)]);
        var stored = Native(descriptor, [4]) with { NativeCode = 8 };

        Assert.False(WiredNativeEditorProjection.TryCompile(9, descriptor, stored, out _));
        Assert.True(WiredNativeEditorProjection.TryCompile(9, descriptor, stored, out var runtime, storedRow: true));
        Assert.Equal([4], runtime.IntParams.ToArray());
        Assert.True(WiredNativeEditorProjection.TryProject(BoxItem(9, descriptor), descriptor, runtime, out var native));
        Assert.Equal(descriptor.EditorCode, native.NativeCode);
    }

    [Fact]
    public void AStoredRowThatNoLongerFitsTheFieldsLoadsWithTheDefaultsOfTheFieldsThatChanged()
    {
        var descriptor = Register(WiredBoxCategory.Action, [new(WiredFieldKind.Number, "A", 0, 0, 5, 1), new(WiredFieldKind.Number, "B", 1, 0, 9, 2), new(WiredFieldKind.Text, "T", Max: 3)]);
        var stored = Native(descriptor, [9, 4, 8], "toolong", [1, 2]);

        Assert.True(WiredNativeEditorProjection.TryCompile(9, descriptor, stored, out var runtime, storedRow: true));

        Assert.Equal([1, 4], runtime.IntParams.ToArray());
        Assert.Equal("too", runtime.Text);
        Assert.Empty(runtime.SelectedItems);
        Assert.True(WiredNativeEditorProjection.IsBound(9, descriptor, runtime));

        var shorter = Native(descriptor, [3]);
        Assert.True(WiredNativeEditorProjection.TryCompile(9, descriptor, shorter, out runtime, storedRow: true));
        Assert.Equal([3, 2], runtime.IntParams.ToArray());
    }

    [Fact]
    public void ALoadedBoxKeepsTheFieldsItWasMadeWithWhenThePluginChangesThem()
    {
        var descriptor = Register(WiredBoxCategory.Action, [new(WiredFieldKind.Number, "A", 0, 0, 5, 1)]);
        var item = BoxItem(9, descriptor);
        Assert.True(WiredNativeEditorProjection.TryCompile(9, descriptor, Native(descriptor, [5]), out var runtime));
        Assert.Equal([1], WiredNativeEditorProjection.Metadata(descriptor.CanonicalName).OwnedDefaults.ToArray());

        WiredBoxRegistry.AddPlugin((descriptor.Plugin! with { Fields = [new(WiredFieldKind.Number, "A", 0, 0, 2, 0), new(WiredFieldKind.Number, "B", 1, 0, 2, 0)] }).Descriptor());

        Assert.True(WiredNativeEditorProjection.IsBound(9, descriptor, runtime));
        Assert.True(WiredNativeEditorProjection.TryProject(item, descriptor, runtime, out var native));
        Assert.Equal([5], native.OwnedIntParams.ToArray());

        Assert.True(WiredBoxRegistry.TryGetPlugin(descriptor.CanonicalName, out var changed));
        Assert.Equal([0, 0], WiredNativeEditorProjection.Metadata(descriptor.CanonicalName).OwnedDefaults.ToArray());
        Assert.True(WiredNativeEditorProjection.TryCompile(9, changed, native, out var reloaded, storedRow: true));
        Assert.Equal([0, 0], reloaded.IntParams.ToArray());
    }

    [Fact]
    public void ThePluginBranchAnswersForSupportCodeMetadataAndDefaults()
    {
        var descriptor = Register(WiredBoxCategory.Action, FormFields);

        Assert.True(WiredNativeEditorProjection.Supports(descriptor.CanonicalName));
        Assert.Equal(descriptor.EditorCode, WiredNativeEditorProjection.Code(descriptor.CanonicalName));

        var metadata = WiredNativeEditorProjection.Metadata(descriptor.CanonicalName);
        Assert.Equal([5, 1, 0, 1], metadata.OwnedDefaults.ToArray());
        Assert.Empty(metadata.FurniAllowed);
        Assert.Equal([0, 200, 201], Assert.Single(metadata.UsersAllowed).ToArray());
        Assert.False(metadata.AllowWall);

        var fresh = WiredNativeEditorProjection.DefaultRuntime(9, descriptor);
        Assert.NotNull(fresh);
        Assert.Equal([5, 1, 0, 1], fresh.IntParams.ToArray());
    }

    [Fact]
    public void AFurniSourceFieldGivesTheBoxTheFurniSourcesOfTheHotel()
    {
        var descriptor = Register(WiredBoxCategory.Condition, [new(WiredFieldKind.FurniPicker, "Furni", Max: 5), new(WiredFieldKind.FurniSource, "From")]);

        Assert.Equal([0, 100, 200, 201], Assert.Single(WiredNativeEditorProjection.Metadata(descriptor.CanonicalName).FurniAllowed).ToArray());
        Assert.True(WiredNativeEditorProjection.TryCompile(9, descriptor, Native(descriptor, [], furni: [200]), out var runtime));
        Assert.Equal(200, runtime.FurniSources["items"]);
    }

    public static TheoryData<string> BorrowableActions() => [.. WiredPluginEditor.Borrowable(WiredBoxCategory.Action)];

    public static TheoryData<string> BorrowableConditions() => [.. WiredPluginEditor.Borrowable(WiredBoxCategory.Condition)];

    public static TheoryData<string> BorrowableTriggers() => [.. WiredPluginEditor.Borrowable(WiredBoxCategory.Trigger)];

    [Theory]
    [MemberData(nameof(BorrowableActions))]
    [MemberData(nameof(BorrowableConditions))]
    [MemberData(nameof(BorrowableTriggers))]
    public void ABoxWithABorrowedEditorGetsTheIntsAsTheEditorSentThem(string builtIn)
    {
        Assert.True(WiredBoxRegistry.TryGet(builtIn, out var borrowed));
        var descriptor = Register(borrowed.Category, [], definition => definition with { Way = WiredEditorWay.Existing, Editor = builtIn, Code = 0 });
        var sent = WiredNativeEditorProjection.DefaultNative(borrowed);

        Assert.Equal(borrowed.EditorCode, descriptor.EditorCode);
        Assert.True(WiredNativeEditorProjection.TryCompile(9, descriptor, sent, out var runtime), builtIn);
        Assert.Equal(sent.OwnedIntParams.ToArray(), runtime.IntParams.ToArray());
        Assert.True(WiredNativeEditorProjection.IsBound(9, descriptor, runtime));
    }

    [Fact]
    public void OnlyEditorsThatBringNoHiddenStateCanBeBorrowed()
    {
        Assert.Contains("wf_act_teleport_to", WiredPluginEditor.Borrowable(WiredBoxCategory.Action));
        Assert.Contains("wf_cnd_actor_in_team", WiredPluginEditor.Borrowable(WiredBoxCategory.Condition));
        Assert.False(WiredPluginEditor.CanBorrow(WiredBoxCategory.Action, "wf_act_match_to_sshot"));
        Assert.False(WiredPluginEditor.CanBorrow(WiredBoxCategory.Action, "wf_act_give_var"));
        Assert.False(WiredPluginEditor.CanBorrow(WiredBoxCategory.Condition, "wf_act_teleport_to"));
        Assert.False(WiredPluginEditor.CanBorrow(WiredBoxCategory.Action, "wf_slc_furni_area"));
    }

    [Fact]
    public void APluginBoxIsFoundByItsInteractionNameOnly()
    {
        var descriptor = Register(WiredBoxCategory.Action, []);
        var byInteraction = new ItemDefinition { ItemName = "some_furni", InteractionName = descriptor.CanonicalName };
        var byItemName = new ItemDefinition { ItemName = descriptor.CanonicalName, InteractionName = "nothing_here" };

        Assert.Same(descriptor.Plugin, byInteraction.WiredDescriptor?.Plugin);
        Assert.Null(byItemName.WiredDescriptor);
        Assert.Equal(InteractionType.WiredEffect, ItemDataManager.ReadInteractionType("some_furni", descriptor.CanonicalName));
        Assert.Equal(InteractionType.None, ItemDataManager.ReadInteractionType(descriptor.CanonicalName, "nothing_here"));
        Assert.False(WiredBoxRegistry.TryGet(descriptor.CanonicalName, out _));
        Assert.False(WiredBoxRegistry.TryGetPlugin("wf_act_toggle_state", out _));
        Assert.True(WiredBoxRegistry.TryGet("wf_act_toggle_state", out var builtIn) && builtIn.Plugin == null);
    }

    [Theory]
    [InlineData("levels", "levels_gate", true)]
    [InlineData("levels", "levels_", false)]
    [InlineData("levels", "gate", false)]
    [InlineData("levels", "other_gate", false)]
    [InlineData("levels", "levels_Gate", false)]
    [InlineData("effect", "effect_box", false)]
    [InlineData("wf", "wf_act_toggle_state", false)]
    public void APluginMayNameABoxOnlyWithItsIdAndNoNameOfTheHotel(string pluginId, string name, bool allowed)
    {
        Assert.Equal(allowed, WiredBoxRegistry.PluginNameRefusal(pluginId, name) == null);
    }

    public void Dispose()
    {
        foreach (var name in _names) {
            WiredBoxRegistry.RemovePlugin(name);
        }
    }

    private WiredBoxDescriptor Register(WiredBoxCategory category, ImmutableArray<WiredPluginField> fields, Func<WiredPluginDefinition, WiredPluginDefinition>? shape = null)
    {
        var name = $"teditor_box{Interlocked.Increment(ref _next)}";
        var definition = new WiredPluginDefinition(name, "teditor", category, WiredPluginDefinition.FirstCode + 7) { Fields = fields };
        definition = shape?.Invoke(definition) ?? definition;
        WiredBoxRegistry.AddPlugin(definition.Descriptor());
        _names.Add(name);
        Assert.True(WiredBoxRegistry.TryGetPlugin(name, out var descriptor));

        return descriptor;
    }

    private static WiredNativeEditorConfiguration Native(WiredBoxDescriptor descriptor, int[] ints, string text = "", uint[]? picks = null,
        int[]? users = null, int[]? furni = null, int delay = 0) => WiredPluginEditor.DefaultNative(descriptor) with
        {
            OwnedIntParams = [.. ints],
            Text = text,
            PrimaryItems = [.. (picks ?? []).Select(Pick)],
            UserSourceTypes = users is null ? WiredPluginEditor.DefaultNative(descriptor).UserSourceTypes : [.. users],
            FurniSourceTypes = furni is null ? WiredPluginEditor.DefaultNative(descriptor).FurniSourceTypes : [.. furni],
            Delay = descriptor.Category == WiredBoxCategory.Action ? delay : null,
        };

    private static WiredNativeItemReference Pick(uint id) => new(id, false);

    private static Item BoxItem(uint id, WiredBoxDescriptor descriptor) => new()
    {
        Id = id,
        Definition = new ItemDefinition { ItemName = descriptor.CanonicalName, InteractionName = descriptor.CanonicalName, InteractionType = InteractionType.WiredEffect },
    };
}
