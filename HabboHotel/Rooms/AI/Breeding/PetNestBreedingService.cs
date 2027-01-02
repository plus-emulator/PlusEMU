using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using Plus.Communication.Packets;
using Plus.Communication.Packets.Outgoing.Pets;
using Plus.Core.Settings;
using Plus.HabboHotel.Catalog;
using Plus.HabboHotel.Catalog.Utilities;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Rooms.AI.Speech;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Rooms.AI.Breeding;

/// <summary>Two pets of the same type that meet at a breeding box make one baby. The box is used up.</summary>
[Singleton]
public interface IPetNestBreedingService
{
    /// <summary>A pet waits at the box. With two pets the owner of the box gets the question. False when the pet can go.</summary>
    bool Wait(Room room, Item nest, RoomUser pet);

    void Confirm(Room room, GameClient session, uint nestId, string name, int firstPetId, int secondPetId);

    void Cancel(Room room, GameClient session, uint nestId);
}

public sealed class PetNestBreedingService(IGnomePackageStore store, ISettingsManager settings, TimeProvider clock) : IPetNestBreedingService
{
    private readonly ConditionalWeakTable<Item, Meeting> _meetings = [];

    public bool Wait(Room room, Item nest, RoomUser pet)
    {
        if (nest.Definition.BreedingBabyType == null) {
            return false;
        }

        var meeting = _meetings.GetOrCreateValue(nest);

        lock (meeting) {
            if (meeting.Dismissed.Remove(pet.PetData!.PetId)) {
                return false;
            }

            meeting.Pets.RemoveAll(waiting => !IsAt(room, nest, waiting));

            if (!meeting.Pets.Contains(pet)) {
                if (meeting.Pets.Count == 2) {
                    return false;
                }

                meeting.Pets.Add(pet);
                meeting.Asked = null;
            }

            if (meeting.Pets.Count == 2) {
                Ask(room, nest, meeting);
            }

            return true;
        }
    }

    public void Cancel(Room room, GameClient session, uint nestId)
    {
        if (FindOwnNest(room, session, nestId) is not { } nest || !_meetings.TryGetValue(nest, out var meeting)) {
            return;
        }

        lock (meeting) {
            Dismiss(meeting);
        }
    }

    public void Confirm(Room room, GameClient session, uint nestId, string name, int firstPetId, int secondPetId)
    {
        if (!ReferenceEquals(session.GetHabbo().CurrentRoom, room)) {
            return;
        }

        if (FindOwnNest(room, session, nestId) is not { } nest || !_meetings.TryGetValue(nest, out var meeting)) {
            session.Send(new NestBreedingResultComposer(nestId, NestBreedingResult.NoNest));

            return;
        }

        lock (nest) {
            lock (meeting) {
                var result = Breed(room, session, nest, meeting, name, [firstPetId, secondPetId]);
                session.Send(new NestBreedingResultComposer(nestId, result.Result));

                if (result.Baby is { } baby) {
                    session.Send(new NestBreedingSuccessComposer(baby.PetId, result.Rarity));
                }
            }
        }
    }

    private (NestBreedingResult Result, Pet? Baby, BabyRarity Rarity) Breed(Room room, GameClient session, Item nest, Meeting meeting, string name, int[] petIds)
    {
        meeting.Pets.RemoveAll(waiting => !IsAt(room, nest, waiting));

        if (meeting.Pets.Count != 2 || !meeting.Pets.Select(pet => pet.PetData!.PetId).Order().SequenceEqual(petIds.Order())) {
            return (NestBreedingResult.PetsMissing, null, default);
        }

        if (PetUtility.CheckPackageName(name).Error != PetPackageNameError.None) {
            return (NestBreedingResult.InvalidName, null, default);
        }

        using var placement = room.GetRoomItemHandler().BeginPlacement();

        if (!placement.Allowed || !ReferenceEquals(room.GetRoomItemHandler().GetItem(nest.Id), nest)) {
            return (NestBreedingResult.NoNest, null, default);
        }

        var chance = NestBreedingChance.Pick(Chances(meeting.Pets[0].PetData!, meeting.Pets[1].PetData!), Random.Shared.Next(100));
        var figure = new PetPackageFigure(nest.Definition.BreedingBabyType!.Value, chance.Palettes[Random.Shared.Next(chance.Palettes.Length)], "ffffff");
        var habbo = session.GetHabbo();
        var opened = store.OpenPetPackage(new(nest.Id, nest.Definition.Id, habbo.Id, habbo.Username, room.RoomId, nest.GetX, nest.GetY, nest.GetZ,
            name, figure, nest.GetZ, null, 0, clock.GetUtcNow()));

        if (opened == null) {
            return (NestBreedingResult.NoNest, null, default);
        }

        Dismiss(meeting);
        room.GetRoomItemHandler().RemoveFurniture(session, nest);
        var baby = opened.Pet;
        var speeches = new List<RandomSpeech>();
        room.GetRoomUserManager().DeployBot(new(baby.PetId, baby.RoomId, "pet", "freeroam", baby.Name, "", baby.Look,
            baby.X, baby.Y, baby.Z, 0, 0, 0, 0, 0, ref speeches, "", 0, baby.OwnerId, false, 0, false, 0), baby);

        return (NestBreedingResult.Success, baby, chance.Rarity);
    }

    // An owner who left the room has lost the question, so the next visit asks it again.
    private void Ask(Room room, Item nest, Meeting meeting)
    {
        if (room.GetRoomUserManager().GetRoomUserByHabbo((int)nest.OwnerId) is not { } owner || ReferenceEquals(owner, meeting.Asked)) {
            return;
        }

        var (first, second) = (meeting.Pets[0].PetData!, meeting.Pets[1].PetData!);
        meeting.Asked = owner;
        owner.GetClient()?.Send(new NestBreedingRequestComposer(nest.Id,
            NestBreedingParent.Of(first), NestBreedingParent.Of(second), Chances(first, second), nest.Definition.BreedingBabyType!.Value));
    }

    private ImmutableArray<NestBreedingChance> Chances(Pet first, Pet second) => NestBreedingChance.Of(settings, first.Level, second.Level);

    private static void Dismiss(Meeting meeting)
    {
        meeting.Dismissed.UnionWith(meeting.Pets.Select(pet => pet.PetData!.PetId));
        meeting.Pets.Clear();
    }

    private static Item? FindOwnNest(Room room, GameClient session, uint nestId) =>
        ReferenceEquals(session.GetHabbo().CurrentRoom, room) && room.GetRoomItemHandler().GetItem(nestId) is { IsTemporary: false, IsBuildersClub: false, Rental: null } nest
            && nest.OwnerId == session.GetHabbo().Id && nest.Definition.BreedingBabyType != null ? nest : null;

    private static bool IsAt(Room room, Item nest, RoomUser pet) =>
        pet.PetData is { } data && room.GetRoomUserManager().TryGetPet(data.PetId, out var current) && ReferenceEquals(current, pet)
        && IsBeside(nest, pet);

    internal static bool IsBeside(Item nest, RoomUser pet) => Math.Abs(nest.GetX - pet.X) <= 1 && Math.Abs(nest.GetY - pet.Y) <= 1;

    private sealed class Meeting
    {
        public List<RoomUser> Pets { get; } = [];
        public HashSet<int> Dismissed { get; } = [];
        public RoomUser? Asked { get; set; }
    }
}
