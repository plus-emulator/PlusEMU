using Plus.Communication.Packets.Incoming.Rooms.AI.Pets;
using Plus.Communication.Packets.Outgoing;
using Plus.Communication.Packets.Outgoing.Pets;
using Plus.HabboHotel.Catalog;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.AI;
using Plus.HabboHotel.Rooms.AI.Breeding;
using Plus.HabboHotel.Rooms.AI.Speech;
using Plus.HabboHotel.Rooms.AI.Types;
using Xunit;

namespace Plus.Tests;

public partial class PlacedFurniRoomTests
{
    [Fact]
    public async Task TwoPetsAtTheBoxMakeABabyWithTheNameOfTheOwner()
    {
        var world = NestWorld();
        Assert.True(world.Service.Wait(_room, world.Nest, world.First));
        Assert.Empty(_client.Sent);
        Assert.True(world.Service.Wait(_room, world.Nest, world.Second));
        Assert.True(world.Service.Wait(_room, world.Nest, world.Second));
        Assert.Equal([ServerPacketHeader.NestBreedingRequestComposer], _client.Sent);

        await new ConfirmPetBreedingEvent(world.Service).Parse(_room, _client, ClientPacket(70, "Baby", 82, 81));
        var request = Assert.Single(world.Store.Requests);
        Assert.Equal((70u, 7, "Baby", 29, null), (request.ItemId, request.OwnerId, request.Name, request.Figure.Type, request.FurniBaseItem));
        Assert.InRange(request.Figure.Palette, 1, 20);
        Assert.Equal([0, 0, 0, 70, 0, 0, 0, 0], _client.Packets.Single(packet => packet.Header == ServerPacketHeader.NestBreedingResultComposer).Body);
        Assert.Equal([0, 0, 0, 90], _client.Packets.Single(packet => packet.Header == ServerPacketHeader.NestBreedingSuccessComposer).Body[..4]);
        Assert.Null(_room.GetRoomItemHandler().GetItem(70));
        Assert.True(_room.GetRoomUserManager().TryGetPet(90, out _));

        world.Service.Confirm(_room, _client, 70, "Baby", 81, 82);
        Assert.Single(world.Store.Requests);
        Assert.Equal(1, _client.Packets.Last().Body[7]);
    }

    [Theory]
    [InlineData("name", NestBreedingResult.InvalidName)]
    [InlineData("other pets", NestBreedingResult.PetsMissing)]
    [InlineData("pet left", NestBreedingResult.PetsMissing)]
    [InlineData("other owner", NestBreedingResult.NoNest)]
    public void AProblemIsToldAndKeepsTheBox(string scenario, NestBreedingResult result)
    {
        var world = NestWorld();
        world.Service.Wait(_room, world.Nest, world.First);
        world.Service.Wait(_room, world.Nest, world.Second);
        _client.Packets.Clear();

        if (scenario == "pet left") {
            _room.GetRoomUserManager().RemoveBot(world.Second.VirtualId, false);
            _client.Packets.Clear();
        }

        if (scenario == "other owner") {
            world.Nest.OwnerId = 8;
        }

        world.Service.Confirm(_room, _client, 70, scenario == "name" ? "bad name" : "Baby", scenario == "other pets" ? 5 : 81, 82);
        Assert.Equal((ServerPacketHeader.NestBreedingResultComposer, (byte)result), (Assert.Single(_client.Packets).Header, _client.Packets[0].Body[7]));
        Assert.Empty(world.Store.Requests);
        Assert.NotNull(_room.GetRoomItemHandler().GetItem(70));
    }

    [Fact]
    public async Task CancelLetsBothPetsGo()
    {
        var world = NestWorld();
        world.Service.Wait(_room, world.Nest, world.First);
        world.Service.Wait(_room, world.Nest, world.Second);
        await new CancelPetBreedingEvent(world.Service).Parse(_room, _client, ClientPacket(70));
        Assert.False(world.Service.Wait(_room, world.Nest, world.First));
        Assert.False(world.Service.Wait(_room, world.Nest, world.Second));
        Assert.True(world.Service.Wait(_room, world.Nest, world.First));
    }

    [Fact]
    public void AnOwnerWhoComesBackIsAskedAgain()
    {
        var world = NestWorld();
        world.Service.Wait(_room, world.Nest, world.First);
        world.Service.Wait(_room, world.Nest, world.Second);
        _room.GetRoomUserManager().RemoveUserFromRoom(_client, false);
        _client.Sent.Clear();
        Assert.True(world.Service.Wait(_room, world.Nest, world.First));
        Assert.Empty(_client.Sent);

        _client.GetHabbo().CurrentRoom = _room;
        Assert.True(_room.GetRoomUserManager().AddAvatarToRoom(_client));
        _client.Sent.Clear();
        Assert.True(world.Service.Wait(_room, world.Nest, world.First));
        Assert.True(world.Service.Wait(_room, world.Nest, world.Second));
        Assert.Equal([ServerPacketHeader.NestBreedingRequestComposer], _client.Sent);
    }

    [Fact]
    public void TrainedParentsHaveABetterChanceOfARareBaby()
    {
        var settings = new TestRoomSettings([]);
        Assert.Equal([1, 3, 4, 92], NestBreedingChance.Of(settings, 1, 1).Select(chance => chance.Percent));
        Assert.Equal([6, 13, 19, 62], NestBreedingChance.Of(settings, 20, 20).Select(chance => chance.Percent));
        settings.Values["pets.breeding.chances"] = "90,90,90";
        settings.Values["pets.breeding.level_chances"] = "wrong";
        Assert.Equal([90, 10, 0, 0], NestBreedingChance.Of(settings, 1, 1).Select(chance => chance.Percent));
        Assert.Equal([BabyRarity.Epic, BabyRarity.Rare, BabyRarity.Rare], new[] { 89, 90, 99 }.Select(roll => NestBreedingChance.Pick(NestBreedingChance.Of(settings, 1, 1), roll).Rarity));
    }

    [Fact]
    public void TheQuestionHasBothParentsAndTheChances()
    {
        var packet = new HabbiconTestSupport.RecordingPacket();
        new NestBreedingRequestComposer(70, new(81, "Rex", 3, "0 2 ffffff", "owner"), new(82, "Max", 4, "0 1 ffffff", "friend"),
            [new(BabyRarity.Epic, 1, [18, 19]), new(BabyRarity.Common, 99, [1])], 29).Compose(packet);
        Assert.Equal([70u, 81, "Rex", 3, "0 2 ffffff", "owner", 82, "Max", 4, "0 1 ffffff", "friend", 2, 1, 2, 18, 19, 99, 1, 1, 29], packet.Writes);
    }

    private (PetNestBreedingService Service, NestStore Store, Item Nest, RoomUser First, RoomUser Second) NestWorld()
    {
        AdmitOwner();
        BreedingFurni(70, "pet_breeding_dog", 0, 2, 2);
        var nest = _room.GetRoomItemHandler().GetItem(70)!;
        nest.Definition.BreedingBabyType = 29;
        var store = new NestStore();
        var (first, second) = (NestPet(81, 2, 2), NestPet(82, 1, 2));
        _client.Sent.Clear();
        _client.Packets.Clear();

        return (new(store, new TestRoomSettings([]), _interactionClock), store, nest, first, second);
    }

    private RoomUser NestPet(int id, int x, int y)
    {
        var pet = NestPetData(id, x, y);
        var speeches = new List<RandomSpeech>();

        return _room.GetRoomUserManager().DeployBot(new(id, RoomId, "pet", "stand", pet.Name, "", pet.Look, x, y, 0, 0, 0, 0, 0, 0, ref speeches, "", 0, 7, false, 0, false, 0), pet);
    }

    private static Pet NestPetData(int id, int x, int y) =>
        new(id, 7, RoomId, "Pet" + id, 0, "1", "ffffff", 0, 100, 100, 0, DateTimeOffset.UnixEpoch, x, y, 0, 0, 0, 0, -1, "", "owner") { ExperienceLevels = [100, 200, 400] };

    private sealed class NestStore : IGnomePackageStore
    {
        public List<PetPackageRequest> Requests { get; } = [];
        public Pet? Open(GnomePackageRequest request, Action<System.Data.IDbConnection, System.Data.IDbTransaction>? storeFood = null) => throw new NotSupportedException();

        public PetPackageOpening? OpenPetPackage(PetPackageRequest request)
        {
            Requests.Add(request);

            return new(NestPetData(90, request.X, request.Y), null);
        }
    }
}
