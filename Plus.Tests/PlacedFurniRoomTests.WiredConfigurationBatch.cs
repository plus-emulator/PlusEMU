using System.Reflection;
using System.Text.Json;
using Dapper;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.Wired;
using Plus.HabboHotel.Items.Wired.Configuration;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.Instance;
using Xunit;

namespace Plus.Tests;

public partial class PlacedFurniRoomTests
{
    [WiredChestDatabaseFact]
    public void FurnitureAndSavedWiredLoadTogetherAndOnlyInvalidBoxesAreSkipped()
    {
        using var db = new WiredChestDatabaseTests.Fixture();
        db.PrepareRoomFurniture();
        using var unopened = db.Database.Connection();
        var probe = new ModernWiredDatabaseProbe.ProbeDatabase(unopened.ConnectionString);
        var (wired, _) = PrepareSpeech(new SpeechClock());
        typeof(WiredComponent).GetField("_configurationStore", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(wired, new WiredConfigurationStore(probe));

        var log = Furni(1000, InteractionType.None, WiredBoxType.None).Definition;
        log.Id = 99;
        log.InteractionName = log.ItemName = "wf_act_log";
        var definitions = db.Definitions.Items;
        definitions.Add(log.Id, log);
        Assert.True(WiredBoxRegistry.TryGet("wf_act_log", out var descriptor));
        var native = WiredNativeEditorProjection.DefaultNative(descriptor) with { Text = "last" };
        db.Connection.Execute("""
            INSERT INTO items(id,user_id,room_id,base_item,extra_data,z)
            SELECT 1000+seq,7,42,99,'',seq FROM seq_0_to_128;
            INSERT INTO items(id,user_id,room_id,base_item,extra_data) VALUES (1129,7,43,99,'');
            INSERT INTO wired_item_configurations(item_id,box_name,schema_version,configuration) VALUES
            (1000,'wf_act_log',1,@First), (1001,'wf_act_log',2,'{'), (1003,'wf_act_log',9,@Last),
            (1004,'wf_act_show_message',2,@Last), (1128,'wf_act_log',2,@Last);
            """, new
        {
            First = LegacyRow("1,0", "first", "", 0, "", "\"users\":0"),
            Last = JsonSerializer.Serialize(native)
        });

        var items = new RoomFurnitureLoader(probe, new TestWiredDefinitions(() => definitions), TestLogging.For<RoomFurnitureLoader>()).Load(RoomId);
        _room.GetRoomItemHandler().LoadFurniture(items);

        Assert.Equal(1, probe.Commands);
        Assert.Equal(130, items.Count);
        Assert.NotNull(_room.GetRoomItemHandler().GetItem(203));
        Assert.False(wired.TryGet(1129, out _));
        Assert.True(wired.TryGet(1000, out var first));
        Assert.Equal("first", Assert.IsAssignableFrom<IWiredConfiguredItem>(first).Configuration.Text);
        Assert.False(wired.TryGet(1001, out _));
        Assert.True(wired.TryGet(1002, out var missing));
        Assert.Equal("", Assert.IsAssignableFrom<IWiredConfiguredItem>(missing).Configuration.Text);
        Assert.False(wired.TryGet(1003, out _));
        Assert.False(wired.TryGet(1004, out _));
        Assert.True(wired.TryGet(1128, out var last));
        Assert.Equal("last", Assert.IsAssignableFrom<IWiredConfiguredItem>(last).Configuration.Text);
        Assert.Equal("{", db.Connection.QuerySingle<string>("SELECT configuration FROM wired_item_configurations WHERE item_id=1001"));
    }

    [WiredChestDatabaseFact]
    public void RoomLoadReadsWiredConfigurationsInBatchesAndDecodesEachRowSeparately() =>
        CheckWiredConfigurationBatch(129, failBatch: false, expectedCommands: 2);

    [WiredChestDatabaseFact]
    public void FailedWiredBatchRetriesTheBoxesIndividually() =>
        CheckWiredConfigurationBatch(4, failBatch: true, expectedCommands: 5);

    private void CheckWiredConfigurationBatch(int count, bool failBatch, int expectedCommands)
    {
        using var db = new WiredChestDatabaseTests.Fixture();
        using var unopened = db.Database.Connection();
        var probe = new ModernWiredDatabaseProbe.ProbeDatabase(unopened.ConnectionString);

        if (failBatch) {
            probe.FailSqlPrefix = "SELECT item_id AS ItemId";
        }

        var (wired, _) = PrepareSpeech(new SpeechClock());
        typeof(WiredComponent).GetField("_configurationStore", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(wired, new WiredConfigurationStore(probe));
        var boxes = Enumerable.Range(0, count).Select(index =>
        {
            var box = Furni((uint)(1000 + index * 3), InteractionType.None, WiredBoxType.None);
            box.RoomId = RoomId;
            box.UserId = 7;
            box.Definition.InteractionName = box.Definition.ItemName = "wf_act_log";
            box.SetState(1, 1, index);

            return box;
        }).ToArray();
        db.Connection.Execute("ALTER TABLE wired_item_configurations ADD schema_version INT NOT NULL DEFAULT 2");
        db.Connection.Execute("""
            INSERT INTO wired_item_configurations(item_id, box_name, schema_version, configuration) VALUES
            (@First, 'wf_act_log', 1, @Start), (@Invalid, 'wf_act_log', 2, '{'), (@Last, 'wf_act_log', 1, @End)
            """, new
        {
            First = boxes[0].Id,
            Invalid = boxes[1].Id,
            Last = boxes[^1].Id,
            Start = LegacyRow("1,0", "first", "", 0, "", "\"users\":0"),
            End = LegacyRow("1,0", "last", "", 0, "", "\"users\":0")
        });

        _room.GetRoomItemHandler().LoadFurniture(boxes);

        Assert.Equal(expectedCommands, probe.Commands);
        Assert.True(wired.TryGet(boxes[0].Id, out var first));
        Assert.Equal("first", Assert.IsAssignableFrom<IWiredConfiguredItem>(first).Configuration.Text);
        Assert.False(wired.TryGet(boxes[1].Id, out _));
        Assert.True(wired.TryGet(boxes[2].Id, out var missing));
        Assert.Equal("", Assert.IsAssignableFrom<IWiredConfiguredItem>(missing).Configuration.Text);
        Assert.True(wired.TryGet(boxes[^1].Id, out var last));
        Assert.Equal("last", Assert.IsAssignableFrom<IWiredConfiguredItem>(last).Configuration.Text);
        Assert.Equal("{", db.Connection.QuerySingle<string>("SELECT configuration FROM wired_item_configurations WHERE item_id=@Id", new { boxes[1].Id }));
    }
}
