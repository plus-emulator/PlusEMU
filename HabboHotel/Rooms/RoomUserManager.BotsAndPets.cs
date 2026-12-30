using System.Diagnostics.CodeAnalysis;
using Plus.Communication.Packets.Outgoing.Rooms.Avatar;
using Plus.Communication.Packets.Outgoing.Rooms.Engine;
using Plus.Core;
using Plus.HabboHotel.Items.Wired.Runtime;
using Plus.HabboHotel.Rooms.AI;
using Plus.HabboHotel.Rooms.AI.MonsterPlants;

namespace Plus.HabboHotel.Rooms;

public partial class RoomUserManager
{
    public RoomUser DeployBot(RoomBot bot, Pet pet)
    {
        var user = new RoomUser(0, _room.RoomId, Interlocked.Increment(ref _primaryPrivateUserId) - 1, _room, null, _chatEmotions, _rewards);
        bot.VirtualId = user.VirtualId;
        var personalId = user.VirtualId;
        user.InternalRoomId = personalId;

        var model = _room.GetGameMap().Model;

        if (bot.X > 0 && bot.Y > 0 && bot.X < model.MapSizeX && bot.Y < model.MapSizeY) {
            user.InitializePosition(bot.X, bot.Y, bot.Z);

            user.SetRot(bot.Rot, false);
        }
        else {
            bot.X = model.DoorX;
            bot.Y = model.DoorY;
            user.InitializePosition(model.DoorX, model.DoorY, model.DoorZ);

            user.SetRot(model.DoorOrientation, false);
        }

        user.BotData = bot;
        user.BotAi = pet?.Type == MonsterPlant.PetType ? new MonsterPlantBot(_clock) : _botAiFactory.Create(bot.AiType, user.VirtualId);

        if (user.IsPet) {
            user.BotAi.Init(bot.BotId, user.VirtualId, _room.RoomId, user, _room);
            user.PetData = pet;
            user.PetData.VirtualId = user.VirtualId;
            user.PetData.Attach(_room, _clients, _rewards);
        }
        else {
            user.BotAi.Init(bot.BotId, user.VirtualId, _room.RoomId, user, _room);
        }

        user.UpdateNeeded = true;
        PublishSpawn(user);

        _room.SendUser(user);

        if (user.IsPet && user.PetData is { } petData) {
            if (_pets.ContainsKey(petData.PetId)) {
                _pets[petData.PetId] = user;
            }
            else {
                _pets.TryAdd(petData.PetId, user);
            }

            PetCount++;
        }
        else if (user.IsBot) {
            if (_bots.ContainsKey(user.BotData.BotId)) {
                _bots[user.BotData.BotId] = user;
            }
            else {
                _bots.TryAdd(user.BotData.Id, user);
            }

            _room.SendPacket(new DanceComposer(user.VirtualId, user.BotData.DanceId));
        }

        return user;
    }

    public void RemoveBot(int virtualId, bool kicked)
    {
        var user = GetRoomUserByVirtualId(virtualId);

        if (user == null || !user.IsBot) {
            return;
        }

        if (_users == null || !_users.TryRemove(new KeyValuePair<int, RoomUser>(user.InternalRoomId, user))) {
            return;
        }

        try {
            _room.GetGameMap().Navigation.Remove(user);

            if (user.IsPet) {
                if (user.PetData is { } petData && _pets.TryRemove(new KeyValuePair<int, RoomUser>(petData.PetId, user))) {
                    PetCount--;
                }
            }
            else {
                _bots.TryRemove(new KeyValuePair<int, RoomUser>(user.BotData.Id, user));
            }

            _room.IceTagLeave(user);
            _room.GetWired()?.BeforeActorLeaves(user);
            user.BotAi?.OnSelfLeaveRoom(kicked);
            _room.SendPacket(new UserRemoveComposer(user.VirtualId));
            _room.GetWired()?.Dispatch(new WiredRuntimeEvent(WiredEventKind.Leave) { Actor = user });
            OnRemove(user);
        }
        finally {
            user.BotAi?.Detach(_room, user);
            user.PetData?.Detach(_room);
            user.Dispose();
        }
    }

    public bool TryGetPet(int petId, [NotNullWhen(true)] out RoomUser? pet) => _pets.TryGetValue(petId, out pet);

    public bool TryGetBot(int botId, [NotNullWhen(true)] out RoomUser? bot) => _bots.TryGetValue(botId, out bot);

    public RoomUser? GetBotByName(string name)
    {
        var match = _bots.Values.FirstOrDefault(x => x.BotData != null && x.BotData.Name.ToLower() == name.ToLower());

        return match?.BotData is { } data ? _bots[data.Id] : null;
    }

    public void UpdatePets() => CapturePetSave(closing: true)?.Invoke();

    internal Action? CapturePetSave(bool closing = false)
    {
        List<RoomPetSave>? changes = null;

        foreach (var (_, user) in _pets) {
            if (user.PetData is not { PetId: > 0 } pet || pet.Meal is { } meal && (!closing || meal.GetAwaiter().GetResult() != false)
                || pet.DbState == PetDatabaseUpdateState.Updated) {
                continue;
            }

            var placement = Volatile.Read(ref pet.Placement);

            if (!TryGetPet(pet.PetId, out var current) || !ReferenceEquals(current, user)) {
                continue;
            }

            pet.DbState = PetDatabaseUpdateState.Updated;
            changes ??= [];
            changes.Add(new(pet.PetId, pet.OwnerId, _room.Id, user.X, user.Y, user.Z,
                pet.Experience, pet.Energy, pet.Nutrition, pet.Respect)
            {
                Origin = (pet, placement)
            });
        }

        if (changes == null) {
            return null;
        }

        return () =>
        {
            foreach (var change in changes) {
                try {
                    _store.SavePet(change);
                }
                catch (Exception error) {
                    change.Origin!.Value.Pet.DbState = PetDatabaseUpdateState.NeedsUpdate;
                    ExceptionLogger.LogException(error);
                }
            }
        };
    }

    private void UpdateBots()
    {
        foreach (var user in GetRoomUsers().ToList()) {
            if (user == null || !user.IsBot || user.BotData.IsTemporary) {
                continue;
            }

            if (user.IsBot) {
                _store.SaveBot(new(user.BotData.BotId, user.X, user.Y, user.Z, user.BotData.Name, user.BotData.Look, user.BotData.Rot));
            }
        }
    }


    public List<Pet> GetPets()
    {
        var pets = new List<Pet>();

        foreach (var user in _pets.Values.ToList()) {
            if (user?.PetData is not { } pet || !user.IsPet) {
                continue;
            }

            pets.Add(pet);
        }

        return pets;
    }
}
