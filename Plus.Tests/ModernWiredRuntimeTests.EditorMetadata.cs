using Plus.HabboHotel.Items.Wired.Configuration;
using Plus.HabboHotel.Items.Wired.Modern.Triggers;
using Xunit;

namespace Plus.Tests;

public partial class ModernWiredRuntimeTests
{
    [Fact]
    public void TriggerSourcesDoNotChangeSharedEditorSettings()
    {
        const string name = "wf_act_show_message";
        var common = WiredNativeEditorProjection.Metadata(name);
        var contextual = WiredNativeEditorProjection.WithTriggerContext(common, WiredNativeEditorProjection.AnyTriggerContext);

        Assert.Same(common, WiredNativeEditorProjection.Metadata(name));
        Assert.Equal([0, 200, 201], Assert.Single(common.UsersAllowed).ToArray());
        Assert.Equal([0, 10, 11, 200, 201], Assert.Single(contextual.UsersAllowed).ToArray());
    }

    [Fact]
    public void NativeTriggerChecksItemIdAndConfigurationContents()
    {
        var (room, _, _) = World();
        const string name = "wf_trg_says_something";
        var descriptor = Descriptor(name);
        var first = new WiredModernTrigger(room, MakeItem(1, name), descriptor);
        var second = new WiredModernTrigger(room, MakeItem(2, name), descriptor);
        Assert.True(WiredNativeTestSupport.TryCompileRuntime(first, new() { IntParams = [0, 0, 0], Text = "hello" }, out var config));
        Assert.True(first.TryValidateConfiguration(config, out var validated, out var error), error);
        Assert.Same(config, validated);

        Assert.False(first.TryValidateConfiguration(config with { Text = "changed" }, out _, out error));
        Assert.Equal("Invalid native trigger authority.", error);
        Assert.False(second.TryValidateConfiguration(config, out _, out error));
        Assert.Equal("Invalid native trigger authority.", error);
    }
}
