using Microsoft.Extensions.Logging;
using Plus.Core.FigureData;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.Chat.Pets.Locale;
using Plus.Plugin.Protocol;

namespace Plus.Plugins;

// Temporary avatars of plugins: avatars without an account that a plugin adds to a room and controls.
internal sealed partial class HotelPluginEnvironment
{
    private const int MostRemovedPerPass = 100;

    public IFigureDataManager? Figures { get; init; }
    public IPetLocale? PetLocale { get; init; }

    public Task<(CallOutcome Outcome, int[] Ids)> AddTemporaryAvatarsAsync(string pluginId, TemporaryAvatarAdd add)
    {
        if (Rooms == null || Figures == null || PetLocale == null) {
            return Task.FromResult<(CallOutcome, int[])>((CallStatus.Unavailable, []));
        }

        if (!Rooms.TryGetRoom((uint)add.RoomId, out var room)) {
            return Task.FromResult<(CallOutcome, int[])>((RoomNotLoaded, []));
        }

        var avatars = add.Avatars.Select(avatar => new TemporaryAvatarRequest((TemporaryAvatarKind)avatar.Kind, avatar.Name.Trim(),
            avatar.Look.Length > 0 ? avatar.Look : Figures.GenerateRandomFigure(avatar.Gender, Random.Shared), avatar.Gender, avatar.OnHorse)).ToList();
        (string? Refusal, int[] Ids) result = (RoomClosed, []);
        room.RunOutsidePass(() => result = room.GetRoomUserManager().AddTemporaryAvatars(pluginId, avatars, add.HasTile ? (add.X, add.Y) : null, add.Rotation, PetLocale));

        return Task.FromResult<(CallOutcome, int[])>(result.Refusal == null ? (CallStatus.Ok, result.Ids) : (new CallOutcome(CallStatus.Invalid, result.Refusal), []));
    }

    public async Task<(CallOutcome Outcome, int Count)> RemoveTemporaryAvatarsAsync(string pluginId, int roomId, int[] ids)
    {
        if (Rooms == null) {
            return (CallStatus.Unavailable, 0);
        }

        if (!Rooms.TryGetRoom((uint)roomId, out var room)) {
            return (RoomNotLoaded, 0);
        }

        return (CallStatus.Ok, await RemoveFromAsync(room, pluginId, ids.Length == 0 ? null : ids));
    }

    public async Task<(CallOutcome Outcome, BatchAnswer Answer)> OrderTemporaryAvatarsAsync(string pluginId, TemporaryAvatarOrderBatch batch)
    {
        if (Rooms == null) {
            return (CallStatus.Unavailable, default);
        }

        if (!Rooms.TryGetRoom((uint)batch.RoomId, out var room)) {
            return (RoomNotLoaded, default);
        }

        var failures = new List<BatchFailure>();
        await Task.Yield();
        room.RunOutsidePass(() =>
        {
            var manager = room.GetRoomUserManager();

            for (var index = 0; index < batch.Orders.Length; index++) {
                var order = batch.Orders[index];

                if (manager.OrderTemporaryAvatar(pluginId, order.Avatar, order.HasTile ? (order.X, order.Y) : null, order.Say) is { } reason) {
                    failures.Add(new(index, reason));
                }
            }
        });

        return (CallStatus.Ok, new(batch.Orders.Length - failures.Count, [.. failures]));
    }

    public async Task RemoveAllTemporaryAvatarsAsync(string pluginId)
    {
        foreach (var room in Rooms?.GetRooms().ToList() ?? []) {
            try {
                await RemoveFromAsync(room, pluginId, null);
            }
            catch (RoomBusyException e) {
                _loggers.CreateLogger<HotelPluginEnvironment>().LogError(e, "The temporary avatars of the plugin {Plugin} could not be removed from room {Room}", pluginId, room.Id);
            }
        }
    }

    // A large removal is spread over passes, so the room tick runs between them.
    private static async Task<int> RemoveFromAsync(Room room, string pluginId, IReadOnlyCollection<int>? ids)
    {
        var total = 0;

        while (true) {
            await Task.Yield();
            var removed = 0;
            room.RunOutsidePass(() => removed = room.GetRoomUserManager().RemoveTemporaryAvatars(pluginId, ids, MostRemovedPerPass));
            total += removed;

            if (removed < MostRemovedPerPass) {
                return total;
            }
        }
    }
}
