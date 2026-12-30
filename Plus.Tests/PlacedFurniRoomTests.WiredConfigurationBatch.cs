using System.Reflection;
using Dapper;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.Wired;
using Plus.HabboHotel.Items.Wired.Configuration;
using Plus.HabboHotel.Rooms.Instance;
using Xunit;

namespace Plus.Tests;

public partial class PlacedFurniRoomTests
{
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
