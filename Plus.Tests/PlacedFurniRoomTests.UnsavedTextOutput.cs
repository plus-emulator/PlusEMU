using System.Collections.Immutable;
using Plus.Communication.Packets.Incoming.Rooms.Furni.Wired;
using Plus.Communication.Packets.Outgoing;
using Plus.HabboHotel.Items.Wired.Configuration;
using Xunit;

namespace Plus.Tests;

// A text output add-on that was placed and never saved is ignored: its stack runs every effect, other placeholders are replaced and its own
// placeholder stays as written.
public partial class PlacedFurniRoomTests
{
    [Theory]
    [InlineData("wf_xtra_text_output_variable")]
    [InlineData("wf_xtra_text_output_username")]
    [InlineData("wf_xtra_text_output_furni_name")]
    public void AnUnsavedTextOutputAddonDoesNotStopItsStack(string unsaved)
    {
        var (wired, actor) = PrepareSameTickVariable();
        AddSpeechBox(301, "wf_trg_says_something", new() { IntParams = [1, 0, 0], Text = "vg1" }, 0);
        AddVariableBox(302, "wf_act_give_var", [1, 0, 7, 1, 0, -10, 0], ["user:993", "n"], 1, 1, 1);
        AddSpeechBox(311, "wf_trg_says_something", new() { IntParams = [1, 0, 0], Text = "go" }, 0, 3, 3);
        AddSpeechBox(312, "wf_act_show_message", new() { IntParams = [0, 1, 34, -1], Text = "g[$(good)] e[$(empty)] end" }, 1, 3, 3);
        AddSpeechBox(313, "wf_act_show_message", new() { IntParams = [0, 1, 34, -1], Text = "other" }, 2, 3, 3);
        var good = WiredBox(314, "wf_xtra_text_output_variable", 3, 3);
        good.Item.GetZ = 3;
        WiredNativeTestSupport.Install(good, WiredNativeEditorProjection.DefaultNative(good.Descriptor) with
        {
            OwnedIntParams = ImmutableArray.Create(0, 1, 0),
            VariableIds = ["user:993"],
            Text = "good"
        });
        Assert.True(_room.GetWired().AddBox(good));
        var empty = WiredBox(315, unsaved, 3, 3);
        empty.Item.GetZ = 4;
        Assert.True(_room.GetWired().AddBox(empty));
        wired.FlushFlashes();
        actor.OnChat(0, "vg1", false);
        wired.OnFastCycle();
        _client.Packets.Clear();

        actor.OnChat(0, "go", false);
        wired.OnFastCycle();

        var messages = SpeechMessages(ServerPacketHeader.ChatComposer);
        Assert.Contains("g[7] e[$(empty)] end", messages);
        Assert.Contains("other", messages);
    }

    // A built-in variable shown as text gives the name of its value. A value without a name shows the number.
    [Theory]
    [InlineData("-247", 1, 65, "Cell Phone")]
    [InlineData("-247", 1, 0, "0")]
    [InlineData("-247", 0, 65, "65")]
    [InlineData("-241", 1, 65, "Cell Phone")]
    [InlineData("-241", 1, 0, "null")]
    public void ATextOutputNamesTheValueOfABuiltinVariable(string variable, int display, int effect, string shown)
    {
        var (actor, _, service) = BuiltInRuntimeRoom();
        actor.SetWiredEffect(effect);
        AddSpeechBox(312, "wf_act_show_message", new() { IntParams = [0, 1, 34, -1], Text = "e[$(eff)]" }, 1, 1, 1);
        PlaceSavedBox(RuntimeBox, "wf_xtra_text_output_variable", 1, 1, 2);
        object[] body = [(int)RuntimeBox, 3, 0, 1, display, "eff\t, ", 0, 1, 100, 1, 0, 1, variable, 0];
        new SaveWiredAddonConfigEvent(service).Parse(_client, ClientPacket(body)).GetAwaiter().GetResult();

        FireRuntimeStack(actor);

        Assert.Contains($"e[{shown}]", SpeechMessages(ServerPacketHeader.ChatComposer));
    }
}
