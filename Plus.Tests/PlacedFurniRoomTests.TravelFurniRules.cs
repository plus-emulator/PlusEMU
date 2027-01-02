using Plus.Communication.Packets.Outgoing;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Permissions;
using Xunit;

namespace Plus.Tests;

// The club hopper needs the club and the costume hopper needs an effect the player put on.
public partial class PlacedFurniRoomTests
{
    private const int Costume = 101;

    [Theory]
    [InlineData("vip_hopper", InteractionType.Hopper, 2)]
    [InlineData("hween12_costume_hopper", InteractionType.Teleport, 1)]
    public void AHopperWithARuleTellsWhatIsMissingAndStaysClosed(string name, InteractionType kind, int notice)
    {
        var hopper = Click(name, kind);

        Assert.Equal(0, hopper.InteractingUser);
        Assert.Equal([notice], Notices());
    }

    [Fact]
    public void TheClubHopperOpensForTheClub()
    {
        var now = TimeProvider.System.GetUtcNow();
        _client.GetHabbo().Access = UserAccess.Create([], membership: new(now.AddDays(1), now, now));

        Assert.Equal(7, Click("vip_hopper", InteractionType.Hopper).InteractingUser);
        Assert.Empty(Notices());
    }

    [Fact]
    public void TheCostumeHopperOpensForACostume()
    {
        Assert.Equal(7, Click("hween12_costume_hopper", InteractionType.Teleport, Costume).InteractingUser);
        Assert.Empty(Notices());
    }

    [Fact]
    public void AnEffectOfTheRoomIsNoCostume()
    {
        Assert.Equal(0, Click("hween12_costume_hopper", InteractionType.Teleport, Costume, Costume).InteractingUser);
        Assert.Equal([1], Notices());
    }

    [Theory]
    [InlineData(InteractionType.Hopper)]
    [InlineData(InteractionType.Teleport)]
    public void OtherHoppersAndTeleportersAskNothing(InteractionType kind)
    {
        Assert.Equal(7, Click("val12_hopper1", kind).InteractingUser);
        Assert.Empty(Notices());
    }

    private Item Click(string name, InteractionType kind, int effect = 0, int roomEffect = 0)
    {
        var item = InteractionItem(10, 1, 1, kind);
        item.Definition.ItemName = name;
        ExecutorActor(1, 0).RoomEffect = roomEffect;
        _client.GetHabbo().Effects!.CurrentEffect = effect;
        item.Interactor.OnTrigger(_client, item, 0, true);

        return item;
    }

    private int[] Notices() => [.. _client.Packets
        .Where(packet => packet.Header == ServerPacketHeader.CustomUserNotificationComposer)
        .Select(packet => (int)packet.Body[3])];
}
