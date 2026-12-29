using Plus.Communication.Flash;
using Plus.Communication.Packets.Outgoing;
using Plus.HabboHotel.Rooms.AI;
using Plus.HabboHotel.Users.Effects;
using Xunit;

namespace Plus.Tests;

public partial class PlacedFurniRoomTests
{
    [Fact]
    public void PetInformationSaysWhetherTheHorseHasARider()
    {
        ExecutorActor(1, 1);
        var horse = ExternalLifecycleHorse(2, 1);
        ExecutorTick();
        var service = new HorseRidingService(Locale());

        Assert.Equal((true, false), HorseMenuState());

        service.Ride(_room, _client, 50, true);
        ExecutorTick();
        Assert.True(horse.RidingHorse);
        Assert.Equal((true, true), HorseMenuState());

        service.Ride(_room, _client, 50, false);
        ExecutorTick();
        Assert.Equal((true, false), HorseMenuState());
    }

    [Fact]
    public void TheRidingEffectEndsWhenTheRiderLeavesTheRoom()
    {
        var rider = ExecutorActor(1, 1);
        var habbo = _client.GetHabbo();
        habbo.Effects = new EffectsComponent(TimeProvider.System);
        habbo.Effects.Init(habbo);
        var horse = ExternalLifecycleHorse(2, 1);
        ExecutorTick();
        new HorseRidingService(Locale()).Ride(_room, _client, 50, true);
        ExecutorTick();
        Assert.True(rider.RidingHorse);
        Assert.Equal(HorseProducts.DefaultRidingEffect, habbo.Effects.CurrentEffect);

        _room.GetRoomUserManager().RemoveUserFromRoom(_client, true, false);

        Assert.False(horse.RidingHorse);
        Assert.Equal(0, habbo.Effects.CurrentEffect);
    }

    private (bool Saddle, bool Rider) HorseMenuState()
    {
        new PetInformationService(TimeProvider.System).SendInformation(_client, 50);
        var input = new FlashIncomingPacket { Buffer = _client.Packets.Last(packet => packet.Header == ServerPacketHeader.PetInformationComposer).Body };
        input.ReadInt();
        input.ReadString();

        for (var field = 0; field < 11; field++) {
            input.ReadInt();
        }

        input.ReadString();
        input.ReadInt();

        return (input.ReadBool(), input.ReadBool());
    }
}
