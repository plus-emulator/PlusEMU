using System.Globalization;
using Plus.Plugin;

namespace Plus.Tests.Plugins.Roomer;

/// <summary>Makes the calls of the rooms API and the furniture directory, and answers with what came back, so the tests can check them.</summary>
public sealed class RoomerPlugin : PluginBase;

/// <summary>A trigger of this plugin that the tests fire.</summary>
[WiredTrigger("roomer_ping")]
public sealed class Ping : IWiredTrigger;

/// <summary>A trigger class without the attribute. It is no trigger of this plugin.</summary>
public sealed class NotMine : IWiredTrigger;

[Command("room")]
public sealed class RoomCommand(IRooms rooms, IFurniDirectory furni) : ICommand
{
    public async ValueTask ExecuteAsync(CommandContext context)
    {
        var words = context.Arguments;

        try {
            context.Reply(words[0] switch
            {
                "find" => await rooms.FindAsync(Room(words[1])) is { } room ? $"{room.Id}:{room.Name}:{room.OwnerId}:{room.OwnerName}" : "none",
                "snap" => await rooms.SnapshotAsync(Room(words[1])) is { } snapshot ? Show(snapshot) : "none",
                "place" => Show(await rooms.PlaceAsync(Room(words[1]), Player(words[2]), [.. words.Skip(3).Select(ToPlace)])),
                "many" => Show(await rooms.PlaceAsync(Room(words[1]), Player(words[2]), [.. Enumerable.Range(0, Number(words[3])).Select(i => new FurniToPlace(120, new(1, 1), 0))])),
                "move" => Show(await rooms.MoveAsync(Room(words[1]), Player(words[2]), [.. words.Skip(3).Select(ToMove)])),
                "pick" => Show(await rooms.PickUpAsync(Room(words[1]), Player(words[2]), [.. words.Skip(3).Select(word => new FurniId(Number(word)))])),
                "create" => (await rooms.CreateAsync(Player(words[1]), string.Join(' ', words.Skip(3)), words[2])).ToString(),
                "copy" => Show(await rooms.CopyAsync(Room(words[1]), new(Player(words[2]), string.Join(' ', words.Skip(4)), words[3] == "furni"))),
                "owner" => await Done(rooms.SetOwnerAsync(Room(words[1]), Player(words[2]))),
                "send" => await Done(rooms.SendPlayerAsync(Player(words[1]), Room(words[2]))),
                "fire" => await Done(rooms.FireTriggerAsync<Ping>(Room(words[1]), new AvatarId(Number(words[2])), new FurniId(Number(words[3])), Number(words[4]))),
                "firebare" => await Done(rooms.FireTriggerAsync<Ping>(Room(words[1]))),
                "foreign" => await Done(rooms.FireTriggerAsync<NotMine>(Room(words[1]))),
                "def" => Show(await furni.FindAsync(Number(words[1]))),
                "defname" => Show(await furni.FindAsync(words[1])),
                "commands" => await ShowCommands(context.Player),
                "friend" => await context.Player.IsFriendAsync(Player(words[1])) ? "yes" : "no",
                "cats" => await Done(context.Player.ShowFriendCategoriesAsync(new(Categories(words[1]), Placements(words[2])))),
                "crowd" => Show(await rooms.AddTemporaryAvatarsAsync(Room(words[1]), [.. Enumerable.Range(1, Number(words[2])).Select(n => Avatar(words, n))],
                    words.Count > 5 ? new Tile(Number(words[4]), Number(words[5])) : null, words.Count > 6 ? Number(words[6]) : 0)),
                "uncrowd" => (await rooms.RemoveTemporaryAvatarsAsync(Room(words[1]), words.Count > 2 ? [.. words.Skip(2).Select(word => new AvatarId(Number(word)))] : null)).ToString(),
                "order" => Show(await rooms.OrderTemporaryAvatarsAsync(Room(words[1]),
                    [new(new(Number(words[2]))) { WalkTo = words[3] == "-" ? null : new Tile(Number(words[3]), Number(words[4])), Say = words.Count > 5 ? string.Join(' ', words.Skip(5)) : "" }])),
                _ => "unknown",
            });
        }
        catch (PluginCallException e) {
            context.Reply($"error {e.Error}: {e.Message}");
        }
        catch (InvalidOperationException e) {
            context.Reply($"error {e.Message}");
        }
    }

    /// <summary>The number of commands, a colon, then "name|usage|description" for each, split by semicolons.</summary>
    private static async Task<string> ShowCommands(IPlayer player)
    {
        var commands = await player.CommandsAsync();

        return $"{commands.Count}:" + string.Join(';', commands.Select(command => $"{command.Name}|{command.Usage}|{command.Description}"));
    }

    /// <summary>"player", "bot", "horse" or "horsebot" as the fourth word; the default is a player.</summary>
    private static TemporaryAvatar Avatar(IReadOnlyList<string> words, int n) => (words.Count > 3 ? words[3] : "player") switch
    {
        "bot" => new($"Bot{n}") { Kind = TemporaryAvatarKind.Bot },
        "horse" => new($"Rider{n}", "hd-180-1", "F") { OnHorse = true },
        "horsebot" => new($"Bot{n}") { Kind = TemporaryAvatarKind.Bot, OnHorse = true },
        _ => new($"Player{n}"),
    };

    /// <summary>"id=name" pairs split by commas, "#count" for that many categories named by their id, or "-" for none.</summary>
    private static FriendCategory[] Categories(string word) => word switch
    {
        "-" => [],
        _ when word.StartsWith('#') => [.. Enumerable.Range(1, Number(word[1..])).Select(id => new FriendCategory(id, $"C{id}"))],
        _ => [.. word.Split(',').Select(pair => pair.Split('=')).Select(pair => new FriendCategory(Number(pair[0]), pair[1]))],
    };

    /// <summary>"friend=category" pairs split by commas, or "-" for none.</summary>
    private static Dictionary<PlayerId, int> Placements(string word) => word == "-"
        ? []
        : word.Split(',').Select(pair => pair.Split('=')).ToDictionary(pair => Player(pair[0]), pair => Number(pair[1]));

    private static string Show(IReadOnlyList<AvatarId> avatars) => "ids " + string.Join(",", avatars.Select(avatar => avatar.Value));

    private static int Number(string word) => int.Parse(word, CultureInfo.InvariantCulture);

    private static RoomId Room(string word) => new(Number(word));

    private static PlayerId Player(string word) => new(Number(word));

    /// <summary>"definition:x:y:rotation", then the state and the height when given.</summary>
    private static FurniToPlace ToPlace(string word)
    {
        var parts = word.Split(':');

        return new(Number(parts[0]), new(Number(parts[1]), Number(parts[2])), Number(parts[3]), parts.Length > 4 ? parts[4] : "",
            parts.Length > 5 ? double.Parse(parts[5], CultureInfo.InvariantCulture) : null);
    }

    /// <summary>"furni:x:y:rotation", then the state and the height when given.</summary>
    private static FurniToMove ToMove(string word)
    {
        var parts = word.Split(':');

        return new(new(Number(parts[0])), new(Number(parts[1]), Number(parts[2])), Number(parts[3]))
        {
            State = parts.Length > 4 ? parts[4] : "",
            Height = parts.Length > 5 ? double.Parse(parts[5], CultureInfo.InvariantCulture) : null,
        };
    }

    private static string Show(BatchResult result) => $"done {result.Done}" + string.Concat(result.Failures.Select(failure => " | " + failure));

    private static string Show(RoomCopyResult copy) => $"room {copy.Room} copied {copy.FurniCopied} left out {copy.FurniLeftOut}";

    private static string Show(FurniDefinition? definition) => definition is not { } found
        ? "none"
        : string.Create(CultureInfo.InvariantCulture,
            $"{found.Id}:{found.ItemName}:{found.PublicName}:{found.Kind}:{found.ClientId}:{found.InteractionName}:{found.Width}x{found.Length}:{found.Height}:{found.CanStack}:{found.CanWalk}:{found.CanSit}");

    private static string Show(RoomSnapshot room)
    {
        var tile = room.Tiles.FirstOrDefault();
        var furni = string.Join(",", room.Furni.Select(item => string.Create(CultureInfo.InvariantCulture,
            $"{item.Id}:{item.DefinitionId}:{item.ItemName}:{item.Tile.X}.{item.Tile.Y}:{item.Height}:{item.Rotation}:{item.State}:{item.OwnerId}")));
        var avatars = string.Join(",", room.Avatars.Select(avatar => $"{avatar.Id}:{avatar.PlayerId}:{avatar.Name}:{avatar.Tile.X}.{avatar.Tile.Y}:{avatar.Team}"));
        var teams = string.Join(",", room.Teams.Select(team => $"{team.Team}={team.Score}/{team.Members.Count}"));

        return string.Create(CultureInfo.InvariantCulture,
            $"{room.Room.Id}:{room.Room.Name}:{room.Room.OwnerId}:{room.Room.OwnerName} {room.Width}x{room.Length} tiles {room.Tiles.Count} first {tile?.Tile.X}.{tile?.Tile.Y}:{tile?.Height}:{tile?.Walkable} avatars {avatars} furni {furni} game {room.GameRunning} teams {teams}");
    }

    private static async ValueTask<string> Done(ValueTask call)
    {
        await call;

        return "ok";
    }
}

[Command("catalog")]
public sealed class CatalogCommand(ICatalog catalog) : ICommand
{
    public async ValueTask ExecuteAsync(CommandContext context)
    {
        try {
            context.Reply(context.Arguments[0] switch
            {
                "revision" => (await catalog.RevisionAsync()).ToString(CultureInfo.InvariantCulture),
                "pages" => Show(await catalog.PagesAsync()),
                "permissions" => Permissions(await catalog.PagesAsync()),
                "access" => Access(await catalog.PagesAsync()),
                "sum" => Sum(await catalog.PagesAsync()),
                "loads" => Loads(await catalog.PagesAsync()),
                _ => "unknown",
            });
        }
        catch (PluginCallException e) {
            context.Reply($"error {e.Error}");
        }
        catch (Exception e) {
            context.Reply($"error {e.GetType().Name}: {e.Message}");
        }
    }

    private static string Show(CatalogPages catalogue) =>
        $"{catalogue.Revision}:" + string.Join(';', catalogue.Pages.Select(page => $"{page.Id}/{page.ParentId}/{page.Caption}[{string.Join('|', page.Texts)}]"));

    private static string Permissions(CatalogPages catalogue) => string.Join(';', catalogue.Pages.Select(page => $"{page.Id}={page.RequiredPermission}"));

    private static string Access(CatalogPages catalogue) =>
        string.Join(';', catalogue.Pages.Select(page => $"{page.Id}={page.RequiredPermission}/{page.IsSwitchedOn}/{page.RequiredClubLevel}"));

    /// <summary>Counts the pages of the large catalogue of the tests, and those that came with their own caption and texts.</summary>
    private static string Sum(CatalogPages catalogue)
    {
        var pages = catalogue.Pages;
        var ordered = pages.Zip(pages.Skip(1)).All(pair => pair.First.Id < pair.Second.Id);
        var whole = pages.Count(page => page.Caption == $"page {page.Id}" && page.Texts.SequenceEqual([$"{page.Id}:{new string('a', 600)}", "", $"{page.Id}:{new string('b', 500)}"]));

        return $"pages={pages.Count} ids={pages.Select(page => page.Id).Distinct().Count()} ordered={ordered} whole={whole}";
    }

    private static string Loads(CatalogPages catalogue) =>
        $"{catalogue.Revision} pages={catalogue.Pages.Count} captions={string.Join(',', catalogue.Pages.Select(page => page.Caption).Distinct())}";
}

[Command("filter")]
public sealed class FilterCommand(IWordFilter filter) : ICommand
{
    public async ValueTask ExecuteAsync(CommandContext context)
    {
        var words = context.Arguments;

        try {
            if (words[0] == "long") {
                var checkedText = await filter.CheckAsync(new string('é', int.Parse(words[1], CultureInfo.InvariantCulture)));
                context.Reply($"{checkedText.Text.Length}|{checkedText.HasBannedWord}");

                return;
            }

            // The length only: the text itself may be too long to whisper back.
            if (words[0] == "size") {
                var filtered = await filter.CheckAsync(words[1]);
                context.Reply($"{filtered.Text.Length}|{filtered.HasBannedWord}");

                return;
            }

            RoomId? room = words[1] == "-" ? null : new RoomId(int.Parse(words[1], CultureInfo.InvariantCulture));
            var result = await filter.CheckAsync(string.Join(' ', words.Skip(2)), room);
            context.Reply($"{result.Text}|{result.HasBannedWord}");
        }
        catch (PluginCallException e) {
            context.Reply($"error {e.Error}");
        }
        catch (Exception e) {
            context.Reply($"error {e.GetType().Name}: {e.Message}");
        }
    }
}

[Command("hide")]
public sealed class HideCommand(IWordFilter filter) : ICommand
{
    public async ValueTask ExecuteAsync(CommandContext context)
    {
        var words = context.Arguments;

        try {
            // "long 5000" asks for one reader with a text of that length, "many 501" for that many readers.
            if (words[0] == "long") {
                var one = await filter.HideForAsync(new string('é', int.Parse(words[1], CultureInfo.InvariantCulture)), [new PlayerId(42)]);
                context.Reply($"{one.Count}");

                return;
            }

            if (words[0] == "many") {
                var readers = Enumerable.Range(1, int.Parse(words[1], CultureInfo.InvariantCulture)).Select(id => new PlayerId(id)).ToList();
                var many = await filter.HideForAsync("apple", readers);
                context.Reply($"{many.Count}|{many.Values.Select(text => text.Length).DefaultIfEmpty().Max()}");

                return;
            }

            // "7,8" are the readers, "-" is nobody.
            var asked = words[0] == "-" ? [] : words[0].Split(',').Select(id => new PlayerId(int.Parse(id, CultureInfo.InvariantCulture))).ToList();
            var hidden = await filter.HideForAsync(string.Join(' ', words.Skip(1)), asked);
            context.Reply(hidden.Count == 0 ? "none" : string.Join(';', hidden.OrderBy(pair => pair.Key.Value).Select(pair => $"{pair.Key.Value}={pair.Value}")));
        }
        catch (PluginCallException e) {
            context.Reply($"error {e.Error}");
        }
        catch (Exception e) {
            context.Reply($"error {e.GetType().Name}: {e.Message}");
        }
    }
}
