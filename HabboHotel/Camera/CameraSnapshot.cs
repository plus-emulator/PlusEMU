using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Plus.HabboHotel.Groups;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.DataFormat;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.Inventory.Furniture;
using Plus.Plugins;

namespace Plus.HabboHotel.Camera;

public sealed record CameraDoor(int X, int Y, int Z, int Direction);

public sealed record CameraSceneItem(
    uint Id,
    int SpriteId,
    string Type,
    int X,
    int Y,
    double Z,
    int Direction,
    int State,
    string WallPosition,
    string ExtraData,
    CameraSceneBranding? Branding = null)
{
    /// <summary>The data that clients in the room get for this furni, when it is more than one text. The serializer writes the fields of its own kind.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public object? Data { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int Extra { get; init; }
}

public sealed record CameraSceneBranding(string ImageUrl, int OffsetX, int OffsetY, int OffsetZ, int Scale, int Alpha);

public sealed record CameraSceneUser(
    int Id,
    int RoomIndex,
    string Figure,
    string Gender,
    int Type,
    int X,
    int Y,
    double Z,
    int Direction,
    int HeadDirection,
    string Posture,
    string PostureParameter,
    string Gesture,
    int Effect,
    int HandItem,
    int Dance,
    bool Blocked = false);

public sealed record CameraScene(
    uint RoomId,
    string Heightmap,
    CameraDoor Door,
    int WallHeight,
    int WallThickness,
    int FloorThickness,
    bool HideWalls,
    string Floor,
    string Wallpaper,
    string Landscape,
    int BackgroundColor,
    IReadOnlyList<CameraSceneItem> Items,
    IReadOnlyList<CameraSceneUser> Users)
{
    /// <summary>What a client needs to draw group badges. Null in a room without group furni.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CameraBadgeParts? BadgeParts { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<PluginPhoto>? Plugins { get; init; }

    /// <summary>The same room as <see cref="CameraRoomPackets"/>, for a client build that reads packets instead of the lists above.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Packets { get; init; }
}

public sealed record CameraBadgeParts(
    ImmutableArray<BadgePartPresentation> Bases,
    ImmutableArray<BadgePartPresentation> Symbols,
    ImmutableArray<BadgeColourPresentation> Colours)
{
    public static CameraBadgeParts Capture(IGroupManager groups) => new(
        [.. groups.BadgeBases.Select(BadgePartPresentation.Capture)],
        [.. groups.BadgeSymbols.Select(BadgePartPresentation.Capture)],
        [.. groups.BadgeBaseColours.Select(BadgeColourPresentation.Capture)]);
}

internal readonly record struct CameraRoomShell(
    uint RoomId,
    string? Heightmap,
    int DoorX,
    int DoorY,
    int DoorZ,
    int DoorDirection,
    int WallHeight,
    int WallThickness,
    int FloorThickness,
    bool HideWalls,
    string? Floor,
    string? Wallpaper,
    string? Landscape);

public static class CameraSnapshotBuilder
{
    public const int MaxHeightmapChars = 65536;
    public const int AvatarUser = 1;
    public const int AvatarPet = 2;
    public const int AvatarRentableBot = 4;

    private static readonly HashSet<string> RendererGestures = new(StringComparer.Ordinal)
    {
        "sml", "agr", "srp", "sad", "joy", "crz", "tng", "eyb", "mis", "puz"
    };

    private static readonly Regex WallPosition = new(
        @"^:w=(-?\d+),(-?\d+)\s+l=(-?\d+),(-?\d+)\s+([lr])$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private const int MaxAdAddressLength = 500;

    private static readonly Regex ExternalAddress = new(
        @"(?:https?:|data:|blob:|javascript:|file:|//)|\u0000",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public static CameraScene Capture(Room room, Habbo photographer)
    {
        ArgumentNullException.ThrowIfNull(room);

        try {
            return Read(room, photographer);
        }
        // The room cycle can change the statuses of a user while they are read or copied.
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or IndexOutOfRangeException) {
            return Read(room, photographer);
        }
    }

    private static CameraScene Read(Room room, Habbo photographer)
    {
        var map = room.GetGameMap();
        var model = map.Model;
        var shell = new CameraRoomShell(
            room.RoomId,
            model.GetRelativeHeightmap(),
            model.DoorX,
            model.DoorY,
            model.DoorZ,
            model.DoorOrientation,
            map.StaticModel.WallHeight,
            room.WallThickness,
            room.FloorThickness,
            room.Hidewall,
            // Clients never receive the "0.0" defaults and keep their own planes (Habbo.cs).
            room.Floor == "0.0" ? null : room.Floor,
            room.Wallpaper == "0.0" ? null : room.Wallpaper,
            room.Landscape);
        Item[] items = [.. room.VisibleFloorItems, .. room.VisibleWallItems];
        // GetRoomUsers() leaves out bots and pets, which clients still see.
        var users = room.GetRoomUserManager().GetUserList().ToArray();

        return Compose(shell, items, users, photographer.Blocks.Blocked, room.Groups) with { Packets = CameraRoomPackets.Capture(room, photographer) };
    }

    internal static CameraScene Compose(CameraRoomShell shell, IReadOnlyList<Item> items, IReadOnlyList<RoomUser> users,
        IReadOnlySet<int>? blockedUsers = null, IGroupManager? groups = null)
    {
        var itemCopy = items.ToArray();
        var userCopy = users.ToArray();
        var sceneItems = new List<CameraSceneItem>(itemCopy.Length);

        foreach (var item in itemCopy) {
            if (TryReadItem(item, out var sceneItem)) {
                sceneItems.Add(sceneItem);
            }
        }

        var sceneUsers = new List<CameraSceneUser>(userCopy.Length);

        foreach (var user in userCopy) {
            if (TryReadUser(user, out var sceneUser)) {
                sceneUsers.Add(sceneUser.Type == AvatarUser && blockedUsers?.Contains(sceneUser.Id) == true ? sceneUser with { Blocked = true } : sceneUser);
            }
        }

        return new CameraScene(
            shell.RoomId,
            Paint(NormalizeHeightmap(shell.Heightmap)),
            new CameraDoor(shell.DoorX, shell.DoorY, shell.DoorZ, shell.DoorDirection),
            shell.WallHeight,
            shell.WallThickness,
            shell.FloorThickness,
            shell.HideWalls,
            Paint(shell.Floor),
            Paint(shell.Wallpaper),
            Paint(shell.Landscape),
            0,
            sceneItems,
            sceneUsers)
        {
            BadgeParts = groups != null && itemCopy.Any(item => item?.Definition is { } definition && GuildFurnitureAppearance.IsGuildFurni(definition)) ? CameraBadgeParts.Capture(groups) : null
        };
    }

    internal static bool TryReadItem(Item? item, out CameraSceneItem sceneItem)
    {
        sceneItem = null!;

        if (item?.Definition == null || item.Id < 1 || !double.IsFinite(item.GetZ) || item.Rotation is < 0 or > 7) {
            return false;
        }

        if (item.Definition.InteractionType is InteractionType.Background) {
            return TryReadAd(item, out sceneItem);
        }

        RoomItemSnapshot snapshot;
        FurnitureDataSnapshot data;
        string extra;

        try {
            snapshot = RoomItemSnapshot.Capture(item);
            (data, extra) = Shown(item, snapshot);
        }
        catch (Exception) {
            return false;
        }

        if (ExternalAddress.IsMatch(extra) || ExternalAddress.IsMatch(item.WallCoordinates ?? "")) {
            return false;
        }

        var type = item.Definition.Type == ItemType.Wall ? "i" : "s";
        var wallPosition = item.WallCoordinates ?? "";

        if (type == "i" && !WallPosition.IsMatch(wallPosition)) {
            return false;
        }

        var state = int.TryParse(extra, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0;
        sceneItem = new CameraSceneItem(
            item.Id,
            item.Definition.SpriteId,
            type,
            item.GetX,
            item.GetY,
            item.GetZ,
            item.Rotation,
            state,
            wallPosition,
            extra)
        {
            Data = data is FurnitureDataSnapshot.Legacy or FurnitureDataSnapshot.Empty ? null : data,
            Extra = type == "s" ? snapshot.FloorExtra : 0
        };

        return true;
    }

    // What a photo needs of the data. A text that nobody can read in a photo stays out, because it may hold a web address.
    private static (FurnitureDataSnapshot Data, string Extra) Shown(Item item, RoomItemSnapshot snapshot)
    {
        if (item.Definition.InteractionType is InteractionType.Gift or InteractionType.Trophy or InteractionType.MusicDisc) {
            return (new FurnitureDataSnapshot.Empty(), "");
        }

        if (item.IsWallItem) {
            return (snapshot.Data, snapshot.WallData);
        }

        if (snapshot.Data is FurnitureDataSnapshot.Legacy legacy) {
            return (legacy, legacy.Value);
        }

        var stored = item.ExtraData?.Serialize() ?? "";

        return snapshot.Data is FurnitureDataSnapshot.Map map && ExternalAddress.IsMatch(stored)
            ? (new FurnitureDataSnapshot.Map([.. map.Values.Where(field => !ExternalAddress.IsMatch(field.Value))]), "")
            : (snapshot.Data, stored);
    }

    // A room ad shows its image in photos, as it does in the room. Its click address never enters a scene.
    private static bool TryReadAd(Item item, out CameraSceneItem sceneItem)
    {
        sceneItem = null!;

        if (item.Definition.Type != ItemType.Floor || item.ExtraData is not MapDataFormat map
            || !map.Data.TryGetValue("imageUrl", out var imageUrl) || !IsWebImage(imageUrl)) {
            return false;
        }

        int Number(string key, int fallback) =>
            map.Data.TryGetValue(key, out var text) && int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value) ? value : fallback;

        sceneItem = new CameraSceneItem(
            item.Id,
            item.Definition.SpriteId,
            "s",
            item.GetX,
            item.GetY,
            item.GetZ,
            item.Rotation,
            0,
            "",
            "",
            new CameraSceneBranding(imageUrl, Number("offsetX", 0), Number("offsetY", 0), Number("offsetZ", 0), Number("scale", 100), Number("alpha", 100)));

        return true;
    }

    private static bool IsWebImage(string value) =>
        value.Length is > 0 and <= MaxAdAddressLength
        && !value.Any(character => char.IsWhiteSpace(character) || char.IsControl(character) || character == '\\')
        && Uri.TryCreate(value, UriKind.Absolute, out var address)
        && (address.Scheme == Uri.UriSchemeHttp || address.Scheme == Uri.UriSchemeHttps)
        && address.UserInfo.Length == 0
        && address.IsDefaultPort;

    internal static bool TryReadUser(RoomUser? user, out CameraSceneUser sceneUser)
    {
        sceneUser = null!;

        if (user == null || user.VirtualId < 0 || !double.IsFinite(user.Z) || user.RotBody is < 0 or > 7 || user.RotHead is < 0 or > 7) {
            return false;
        }

        var statuses = user.Statusses == null
            ? new Dictionary<string, string>(StringComparer.Ordinal)
            : new Dictionary<string, string>(user.Statusses, StringComparer.Ordinal);
        var (posture, parameter, gesture) = Motions(statuses, user.IsWalking);

        if (ExternalAddress.IsMatch(parameter) || ExternalAddress.IsMatch(gesture)) {
            return false;
        }

        try {
            if (user.IsPet) {
                var petLook = user.PetData?.Look ?? "";

                if (user.PetData == null || ExternalAddress.IsMatch(petLook)) {
                    return false;
                }

                sceneUser = User(
                    user.BotAi?.BaseId ?? user.PetData.PetId,
                    user, petLook, "", AvatarPet, posture, parameter, gesture, (int)user.CurrentItemEffect);

                return true;
            }

            if (user.IsBot) {
                if (user.BotData == null) {
                    return false;
                }

                var figure = user.BotData.Look ?? "";
                var gender = (user.BotData.Gender ?? "").ToLowerInvariant();

                if (ExternalAddress.IsMatch(figure) || ExternalAddress.IsMatch(gender)) {
                    return false;
                }

                sceneUser = User(
                    user.BotAi?.BaseId ?? user.BotData.BotId,
                    user, figure, gender, AvatarRentableBot, posture, parameter, gesture, (int)user.CurrentItemEffect);

                return true;
            }

            var habbo = user.GetClient()?.GetHabbo();

            if (habbo == null) {
                return false;
            }

            var look = habbo.Look ?? "";
            var userGender = (habbo.Gender ?? "").ToLowerInvariant();

            if (ExternalAddress.IsMatch(look) || ExternalAddress.IsMatch(userGender)) {
                return false;
            }

            var effect = user.ShownEffect;
            sceneUser = User(habbo.Id, user, look, userGender, AvatarUser, posture, parameter, gesture, effect);

            return true;
        }
        catch (Exception) {
            return false;
        }
    }

    internal static (string Posture, string Parameter, string Gesture) Motions(IReadOnlyDictionary<string, string> statuses, bool walking)
    {
        string posture;
        string parameter;

        if (statuses.TryGetValue("lay", out var lay)) {
            posture = "lay";
            parameter = lay ?? "";
        }
        else if (statuses.TryGetValue("sit", out var sit)) {
            posture = "sit";
            parameter = sit ?? "";
        }
        else if (walking || statuses.ContainsKey("mv")) {
            posture = "mv";
            parameter = statuses.TryGetValue("mv", out var move) ? move ?? "" : "";
        }
        else {
            posture = "std";
            parameter = "";
        }

        var gesture = statuses.TryGetValue("gst", out var acted) && !string.IsNullOrEmpty(acted)
            ? acted
            : statuses.TryGetValue("sign", out var sign) && !string.IsNullOrEmpty(sign) ? sign : "";

        return (posture, parameter, gesture);
    }

    private static CameraSceneUser User(
        int id, RoomUser user, string figure, string gender, int type,
        string posture, string parameter, string gesture, int effect) =>
        new(id, user.VirtualId, figure, gender, type, user.X, user.Y, user.Z, user.RotBody, user.RotHead,
            posture, parameter, RendererGestures.Contains(gesture) ? gesture : "", effect, user.CarryItemId, user.DanceId);

    internal static string NormalizeHeightmap(string? heightmap)
    {
        if (string.IsNullOrEmpty(heightmap)) {
            return "";
        }

        var normalized = heightmap.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\n', '\r');

        if (normalized.Length > MaxHeightmapChars) {
            throw new InvalidOperationException("Room exceeds camera map limit");
        }

        return normalized;
    }

    private static string Paint(string? value)
    {
        if (string.IsNullOrEmpty(value) || ExternalAddress.IsMatch(value)) {
            return "";
        }

        return value;
    }
}
