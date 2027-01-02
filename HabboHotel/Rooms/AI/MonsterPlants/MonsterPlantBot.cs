using Plus.Communication.Packets.Outgoing.Pets;
using Plus.Communication.Packets.Outgoing.Rooms.AI.Pets;
using Plus.Communication.Packets.Outgoing.Rooms.Engine;
using Plus.HabboHotel.GameClients;

namespace Plus.HabboHotel.Rooms.AI.MonsterPlants;

/// <summary>A question to breed with another owner's plant. It ends when an owner or a plant leaves or a plant can no longer breed.</summary>
internal sealed record PlantBreedingRequest(int AskerPetId, int AskedPetId, RoomUser Asker, RoomUser Asked, RoomUser AskedPlant)
{
    internal bool HasBothOwners => Asker.GetClient() != null && Asked.GetClient() != null;

    internal bool HasAskedPlant(Room room, DateTimeOffset now) => room.GetRoomUserManager().TryGetPet(AskedPetId, out var plant)
        && ReferenceEquals(plant, AskedPlant) && plant.PetData?.Plant?.CanBreedNow(now) == true;

    internal void TellAskedItIsCancelled() =>
        Asked.GetClient()?.Send(new PlantBreedingStateComposer(PlantBreedingState.Cancelled, AskedPetId, AskerPetId));

    internal void TellAskerItIsCancelled() =>
        Asker.GetClient()?.Send(new PlantBreedingStateComposer(PlantBreedingState.Cancelled, AskerPetId, AskedPetId));
}

/// <summary>
/// A monster plant never walks, talks or greets. It shows its growth as a room posture and tells the room when it
/// reaches a new level or when its breeding or revival state changes.
/// </summary>
public sealed class MonsterPlantBot(TimeProvider clock) : BotAi
{
    private int _level;
    private (bool CanBreed, bool CanRevive)? _state;

    private PlantBreedingRequest? _breedingRequest;

    internal PlantBreedingRequest? BreedingRequest => Volatile.Read(ref _breedingRequest);

    internal void Ask(PlantBreedingRequest request) => Volatile.Write(ref _breedingRequest, request);

    /// <summary>The room tick and an owner's answer can end the same request. Only the first one gets true.</summary>
    internal bool TryEndRequest(PlantBreedingRequest request) =>
        ReferenceEquals(Interlocked.CompareExchange(ref _breedingRequest, null, request), request);

    public override void OnSelfEnterRoom() => Refresh(false);
    public override void OnSelfLeaveRoom(bool kicked) => CancelRequest();
    public override void OnUserEnterRoom(RoomUser user) { }
    public override void OnUserLeaveRoom(GameClient client) { }
    public override void OnUserSay(RoomUser user, string message) { }
    public override void OnUserShout(RoomUser user, string message) { }

    public override void OnTimerTick()
    {
        if (BreedingRequest is { } request && !CanStillBreed(request)) {
            CancelRequest();
        }

        Refresh(true);
    }

    private bool CanStillBreed(PlantBreedingRequest request)
    {
        var now = clock.GetUtcNow();

        return request.HasBothOwners && GetRoomUser()?.PetData?.Plant?.CanBreedNow(now) == true
            && GetRoom() is { } room && request.HasAskedPlant(room, now);
    }

    private void CancelRequest()
    {
        if (BreedingRequest is { } request && TryEndRequest(request)) {
            request.TellAskerItIsCancelled();
            request.TellAskedItIsCancelled();
        }
    }

    /// <summary>Tells the room at once when the plant's level or breeding or revival state changed.</summary>
    public void Announce() => Refresh(true);

    /// <summary>A plant's gesture lasts one status update.</summary>
    public void Gesture(string gesture)
    {
        if (GetRoomUser() is not { } user || GetRoom() is not { } room) {
            return;
        }

        room.SendPacket(new UserUpdateComposer([RoomUserStatusSnapshot.Capture(user, gesture)]));
        user.UpdateNeeded = true;
    }

    private void Refresh(bool announce)
    {
        if (GetRoomUser() is not { PetData: { Plant: { } plant } pet } user) {
            return;
        }

        var now = clock.GetUtcNow();
        var posture = plant.Posture(now);

        if (!user.Statusses.ContainsKey(posture)) {
            user.Statusses.Clear();
            user.Statusses[posture] = "";
            user.UpdateNeeded = true;
        }

        var level = plant.Level(now);
        var state = (plant.CanBreedNow(now), plant.IsDead(now));
        var room = GetRoom();

        if (announce && room != null) {
            if (level != _level) {
                room.SendPacket(new PetLevelUpdateComposer(user.VirtualId, pet.PetId, level));
            }

            if (_state != state) {
                room.SendPacket(new PetStatusUpdateComposer(user.VirtualId, pet.PetId, state.Item1, false, state.Item2, plant.BreedingPermission));
            }
        }

        _level = level;
        _state = state;
    }
}
