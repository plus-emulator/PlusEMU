using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.Wired;
using Plus.HabboHotel.Items.Wired.Variables;
using Xunit;

namespace Plus.Tests;

public partial class PlacedFurniRoomTests
{
    [Theory]
    [InlineData("object", "depart")]
    [InlineData("object", "revoke")]
    [InlineData("write", "revoke")]
    [InlineData("write", "dispose")]
    [InlineData("manage", "depart")]
    public void VariableEditRechecksAccessAfterWaitingForTheRoom(string editor, string change)
    {
        WallSnapshotInstallStore();
        var floor = Furni(302, InteractionType.None, WiredBoxType.None);
        floor.RoomId = RoomId;
        _room.GetRoomItemHandler().LoadFurniture([floor]);
        var directory = new WallBuiltinDirectory(_room);
        directory.Definitions[900] = new(900, RoomId, 7, "custom", WiredVariableTarget.Furni,
            WiredVariableAvailability.RoomActive, true);
        var module = InspectionInstallModule(directory);
        var holder = WiredVariableRuntimeFrames.FurniHolder(floor);
        var reference = new WiredVariableReference(WiredVariableTarget.Furni, "custom:900");
        var frame = new WiredVariableFrame(RoomId, [holder]);
        Assert.True(module.Mutate(reference, holder, WiredVariableMutation.Give, 10, frame));
        module.DrainChanges();
        _client.Packets.Clear();
        var service = new WiredVariableMenuService();
        var request = new WiredVariableMenuWrite(0, WiredVariableTarget.Furni, 302, 900, 20, "");

        void Edit()
        {
            switch (editor) {
                case "object":
                    service.WriteObject(_room, _client, new(0, 302, "furni:900", 20, 0));
                    break;
                case "write":
                    service.WriteExact(_room, _client, request);
                    break;
                case "manage":
                    service.Manage(_room, _client, request);
                    break;
            }
        }

        Exception? failure = null;
        var writer = new Thread(() =>
        {
            try {
                Edit();
            }
            catch (Exception error) {
                failure = error;
            }
        });

        lock (_room.NavigationSync) {
            writer.Start();
            Assert.True(SpinWait.SpinUntil(() => (writer.ThreadState & ThreadState.WaitSleepJoin) != 0, TimeSpan.FromSeconds(5)));

            switch (change) {
                case "depart":
                    _client.GetHabbo().CurrentRoom = null!;
                    break;
                case "revoke":
                    _room.OwnerId = 99;
                    break;
                case "dispose":
                    _room.MDisposed = true;
                    break;
            }
        }

        Assert.True(writer.Join(TimeSpan.FromSeconds(5)));
        Assert.Null(failure);
        Assert.Empty(module.DrainChanges());
        Assert.Empty(_client.Packets);

        _room.MDisposed = false;
        _room.OwnerId = 7;
        _client.GetHabbo().CurrentRoom = _room;
        Assert.Equal(10, module.Read(reference, holder, frame)!.Value);
        var repliedUnderLock = false;
        _client.BeforeCapture = _ => repliedUnderLock |= Monitor.IsEntered(_room.NavigationSync);
        Edit();
        Assert.Equal(20, module.Read(reference, holder, frame)!.Value);
        Assert.False(repliedUnderLock);

        if (editor != "object") {
            Assert.Contains(_client.Packets, packet => packet.Header == (editor == "write" ? 9480u : 5103u));
        }
    }
}
