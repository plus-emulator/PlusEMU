using Plus.HabboHotel.Rooms.AI;
using Plus.HabboHotel.Rooms.AI.Speech;
using Plus.HabboHotel.Rooms.Chat.Pets.Locale;
using Plus.HabboHotel.Rooms.PathFinding;

namespace Plus.HabboHotel.Rooms;

public enum TemporaryAvatarKind
{
    Player = 1,
    Bot = 2,
}

/// <summary>An avatar without an account that a plugin adds to a room. It is never saved.</summary>
public sealed record TemporaryAvatarRequest(TemporaryAvatarKind Kind, string Name, string Look, string Gender, bool OnHorse);

/// <summary>What the room shows for a temporary player avatar.</summary>
internal sealed record TemporaryAvatar(string Name, string Look, string Gender);

public partial class RoomUserManager
{
    /// <summary>The temporary avatars and their horses that one room holds.</summary>
    public const int MaxTemporaryAvatars = 2000;

    // The horse body dyes, as HorseCustomizationService maps them.
    private static readonly int[] HorseRaces = [2, 6, 10, 14, 18, 22, 26, 30, 34, 38, 42, 46, 50, 54, 58, 61, 65, 69, 73];

    private readonly Dictionary<int, TemporaryEntry> _temporary = [];
    private int _nextTemporaryId;

    private sealed record TemporaryEntry(string Owner, RoomUser Avatar, RoomUser? Horse);

    internal int TemporaryEntityCount
    {
        get
        {
            lock (_cycleSync) {
                return CountTemporary();
            }
        }
    }

    private int CountTemporary() => _temporary.Values.Sum(entry => entry.Horse == null ? 1 : 2);

    /// <summary>Adds avatars on one tile and returns their room ids, or a reason why none were added.</summary>
    public (string? Refusal, int[] Ids) AddTemporaryAvatars(string owner, IReadOnlyList<TemporaryAvatarRequest> avatars, (int X, int Y)? tile, int rotation, IPetLocale locale)
    {
        lock (_cycleSync) {
            if (_disposed) {
                return ("The room was closed.", []);
            }

            var map = _room.GetGameMap();
            var model = map.Model;
            var (x, y) = tile ?? (model.DoorX, model.DoorY);

            // The door may lie outside the floor, as players come in there too.
            if (tile != null && (x < 0 || y < 0 || x >= model.MapSizeX || y >= model.MapSizeY || model.SqState[x, y] == SquareState.Blocked)) {
                return ("The tile is not part of the room.", []);
            }

            var held = CountTemporary();
            var added = avatars.Sum(avatar => avatar.OnHorse ? 2 : 1);

            if (held + added > MaxTemporaryAvatars) {
                return ($"This room has {held} temporary avatars and horses. A room holds at most {MaxTemporaryAvatars}.", []);
            }

            if (!TemporaryAvatarBudget.TryHold(this, held + added)) {
                return ($"The hotel holds at most {TemporaryAvatarBudget.GlobalMax} temporary avatars and horses.", []);
            }

            var z = tile == null ? model.DoorZ : map.SqAbsoluteHeight(x, y);
            var turn = tile == null ? model.DoorOrientation : rotation;
            var ids = new int[avatars.Count];

            for (var i = 0; i < avatars.Count; i++) {
                var avatar = avatars[i];
                var user = avatar.Kind == TemporaryAvatarKind.Bot ? SpawnTemporaryBot(avatar, x, y, z, turn) : SpawnTemporaryPlayer(avatar, x, y, z, turn);
                RoomUser? horse = null;

                if (avatar.OnHorse && avatar.Kind == TemporaryAvatarKind.Player) {
                    horse = SpawnTemporaryHorse(x, y, z, turn);
                    map.Navigation!.Mounts.Ride(user, horse, true, locale);
                }

                _temporary[user.VirtualId] = new(owner, user, horse);
                ids[i] = user.VirtualId;
            }

            TemporaryAvatarBudget.Hold(this, CountTemporary());

            return (null, ids);
        }
    }

    /// <summary>Removes at most <paramref name="most"/> avatars of one owner. Null ids removes any of them. Returns how many avatars were removed.</summary>
    public int RemoveTemporaryAvatars(string owner, IReadOnlyCollection<int>? ids, int most = MaxTemporaryAvatars)
    {
        lock (_cycleSync) {
            if (_disposed) {
                return 0;
            }

            var gone = _temporary.Values.Where(entry => entry.Owner == owner && (ids == null || ids.Contains(entry.Avatar.VirtualId))).Take(most).ToList();
            var map = _room.GetGameMap();

            foreach (var entry in gone) {
                _temporary.Remove(entry.Avatar.VirtualId);

                if (entry.Horse is { } horse) {
                    map.RemoveUserFromMap(horse, horse.Coordinate);
                    RemoveBot(horse.VirtualId, false);
                }

                if (entry.Avatar.IsBot) {
                    map.RemoveUserFromMap(entry.Avatar, entry.Avatar.Coordinate);
                    RemoveBot(entry.Avatar.VirtualId, false);
                }
                else {
                    RemoveRoomUser(entry.Avatar, true);
                }
            }

            TemporaryAvatarBudget.Hold(this, CountTemporary());

            return gone.Count;
        }
    }

    /// <summary>Makes an avatar of the owner walk to a tile, say a text, or both. Returns a reason when it could not.</summary>
    public string? OrderTemporaryAvatar(string owner, int id, (int X, int Y)? walkTo, string say)
    {
        lock (_cycleSync) {
            if (_disposed || !_temporary.TryGetValue(id, out var entry) || entry.Owner != owner) {
                return "The avatar is not a temporary avatar of this plugin in this room.";
            }

            if (walkTo is { } to) {
                var model = _room.GetGameMap().Model;

                if (to.X < 0 || to.Y < 0 || to.X >= model.MapSizeX || to.Y >= model.MapSizeY) {
                    return "The tile is not part of the room.";
                }

                entry.Avatar.MoveTo(to.X, to.Y, MoveOrigin.Bot);
            }

            if (say.Length > 0) {
                entry.Avatar.Chat(say);
            }

            return null;
        }
    }

    private RoomUser SpawnTemporaryPlayer(TemporaryAvatarRequest request, int x, int y, double z, int rotation)
    {
        // Negative ids cannot collide with real users or pets.
        var id = --_nextTemporaryId;
        var user = new RoomUser(id, _room.RoomId, Interlocked.Increment(ref _primaryPrivateUserId) - 1, _room, null, _chatEmotions, _rewards)
        {
            Temporary = new(request.Name, request.Look, request.Gender)
        };
        user.InternalRoomId = user.VirtualId;
        user.InitializePosition(x, y, z);
        user.SetRot(rotation, false);
        user.AllowOverride = true;
        user.UpdateNeeded = true;
        PublishSpawn(user);
        _room.SendUser(user);

        return user;
    }

    private RoomUser SpawnTemporaryBot(TemporaryAvatarRequest request, int x, int y, double z, int rotation)
    {
        var id = --_nextTemporaryId;
        var speeches = new List<RandomSpeech>();
        var bot = new RoomBot(id, _room.RoomId, "generic", "freeroam", request.Name, "", request.Look, x, y, z, rotation,
            0, 0, 0, 0, ref speeches, request.Gender, 0, 0, false, 60, false, 0)
        { IsTemporary = true };
        var user = DeployBot(bot, null!);
        user.AllowOverride = true;
        user.BotAi?.OnSelfEnterRoom();

        return user;
    }

    private RoomUser SpawnTemporaryHorse(int x, int y, double z, int rotation)
    {
        var id = --_nextTemporaryId;
        var pet = new Pet(id, 0, _room.RoomId, $"Horse{-id}", 15, HorseRaces[Random.Shared.Next(HorseRaces.Length)].ToString(), "FFFFFF",
            0, 100, 100, 0, null, x, y, z, Random.Shared.Next(9, 11), 1, 1, -1, "", "");
        var speeches = new List<RandomSpeech>();
        var bot = new RoomBot(id, _room.RoomId, "pet", "freeroam", pet.Name, "", pet.Look, x, y, z, rotation,
            0, 0, 0, 0, ref speeches, "", 0, 0, false, 0, false, 0)
        { IsTemporary = true };

        return DeployBot(bot, pet);
    }

    private void ReleaseTemporaryAvatarsOnDispose()
    {
        _temporary.Clear();
        TemporaryAvatarBudget.Hold(this, 0);
    }
}
