using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Plus.Plugin;

namespace Plus.Tests.Plugins.Keeper;

/// <summary>Keeps notes in tables and counts chat lines per player, so the tests can check plugin storage and player data.</summary>
public sealed class KeeperPlugin : PluginBase
{
    /// <summary>The players and their chat counts as the plugin saw them when it started.</summary>
    public static string StartedWith { get; private set; } = "";

    public override ValueTask StartAsync(IPluginContext context, CancellationToken cancellation)
    {
        var online = context.Services.GetRequiredService<IPlayers>().Online.OrderBy(player => player.Id.Value);
        StartedWith = string.Join(",", online.Select(player => $"{player.Name}:{player.Data<Stats>().Chats}").DefaultIfEmpty("nobody"));

        return ValueTask.CompletedTask;
    }
}

public static class KeeperKeys
{
    [PermissionKey(Description = "Gets the VIP mark of the keeper")]
    public const string Vip = "keeper.vip";

    [PermissionKey(Description = "How many notes a player may keep", HasNumber = true)]
    public const string MaxNotes = "keeper.max_notes";

    /// <summary>A key of the hotel. The plugin declares it only to read it.</summary>
    [PermissionKey]
    public const string FilterBypass = "chat.filter_bypass";
}

public enum Mood
{
    Calm,
    Happy,
    Loud,
}

[Table("notes")]
public sealed class Note
{
    [Key]
    public int Id { get; set; }

    [MaxLength(40)]
    public string Text { get; set; } = "";

    [Index]
    public long Score { get; set; }

    public bool Pinned { get; set; }
    public double Weight { get; set; }
    public DateTime At { get; set; }
    public Mood Mood { get; set; }
    public PlayerId Author { get; set; }
}

[Table("visits")]
public sealed class Visit
{
    [Key(0)]
    public PlayerId Player { get; set; }

    [Key(1)]
    public RoomId Room { get; set; }

    public long Times { get; set; }
}

[PlayerData("stats")]
public sealed class Stats
{
    public PlayerId PlayerId { get; set; }
    public long Chats { get; set; }
    public string LastText { get; set; } = "";
}

public sealed class ChatCounter(IPlayers players) : IEventHandler<PlayerChatted>, IEventHandler<PlayerLoggedIn>
{
    private static readonly PlayerId Reader = new(1);

    public async ValueTask HandleAsync(PlayerChatted e, EventContext context)
    {
        // A slow handler, so a test can let events wait in the queue of the plugin.
        if (e.Text == "slow") {
            await Task.Delay(400, CancellationToken.None);
        }

        var stats = e.Player.Data<Stats>();
        stats.Chats++;
        stats.LastText = e.Text;
    }

    public ValueTask HandleAsync(PlayerLoggedIn e, EventContext context) =>
        players.Find(Reader)?.WhisperAsync($"login {e.Player.Name} chats={e.Player.Data<Stats>().Chats} id={e.Player.Data<Stats>().PlayerId}") ?? ValueTask.CompletedTask;
}

/// <summary>Two hooks for the same question in one plugin. Each has its own place in the order and its own rule for errors.</summary>
[HookOptions(Order = 5)]
public sealed class EarlyMark : IHook<PlayerChatting>
{
    public void Handle(PlayerChatting e)
    {
        if (e.Text.StartsWith("early-fail", StringComparison.Ordinal)) {
            throw new InvalidOperationException("the early hook failed on purpose");
        }

        // A hook may read rights, because they are kept in the plugin process.
        if (e.Text == "vip?") {
            e.Text = e.Player.Has(KeeperKeys.Vip) ? "a vip" : "no vip";
        }

        if (e.Text.Contains("order", StringComparison.Ordinal) || e.Text.Contains("fail", StringComparison.Ordinal)) {
            e.Text += " [k5]";
        }
    }
}

[HookOptions(Order = 30, CancelOnError = true)]
public sealed class LateMark : IHook<PlayerChatting>
{
    public void Handle(PlayerChatting e)
    {
        if (e.Text.StartsWith("late-fail", StringComparison.Ordinal)) {
            throw new InvalidOperationException("the late hook failed on purpose");
        }

        if (e.Text.Contains("order", StringComparison.Ordinal) || e.Text.Contains("fail", StringComparison.Ordinal)) {
            e.Text += " [k30]";
        }
    }
}

/// <summary>Shows the rights of the player as the plugin knows them. Only a player with the key of the command may use it.</summary>
[Command("rights", Permission = "keeper.use")]
public sealed class RightsCommand : ICommand
{
    public ValueTask ExecuteAsync(CommandContext context)
    {
        var player = context.Player;
        string undeclared;

        try {
            undeclared = player.Has("keeper.other").ToString();
        }
        catch (InvalidOperationException) {
            undeclared = "refused";
        }

        context.Reply($"vip={player.Has(KeeperKeys.Vip)} use={player.Has("keeper.use")} bypass={player.Has(KeeperKeys.FilterBypass)} notes={player.Number(KeeperKeys.MaxNotes, 3)} other={undeclared}");

        return ValueTask.CompletedTask;
    }
}

/// <summary>Gives and takes with once-only keys and reads profiles, so the tests can check these calls.</summary>
[Command("grant")]
public sealed class GrantCommand(IPlayers players) : ICommand
{
    public async ValueTask ExecuteAsync(CommandContext context)
    {
        var words = context.Arguments;

        try {
            context.Reply(words[0] switch
            {
                "give" => (await players.Actions.GiveCurrencyAsync(new(int.Parse(words[1])), Currency.Credits, int.Parse(words[2]), words[3])).ToString(),
                "take" => (await players.Actions.TakeCurrencyAsync(new(int.Parse(words[1])), Currency.Diamonds, int.Parse(words[2]), OnceKey.Forever(words[3]))).ToString(),
                "badge" => (await players.Actions.GiveBadgeAsync(context.Player.Id, words[1], words[2])).ToString(),
                "unbadge" => (await players.Actions.TakeBadgeAsync(context.Player.Id, words[1], words[2])).ToString(),
                "profiles" => Show(await players.ProfilesAsync(words.Skip(1).Select(word => new PlayerId(int.Parse(word))).ToList())),
                "profile" => Show(int.TryParse(words[1], out var id) ? await players.ProfileAsync(new PlayerId(id)) : await players.ProfileAsync(words[1])),
                _ => "unknown",
            });
        }
        catch (PluginCallException e) {
            context.Reply($"error {e.Error}: {e.Message}");
        }
    }

    private static string Show(IReadOnlyDictionary<PlayerId, PlayerProfile> profiles) =>
        string.Join(",", profiles.Values.OrderBy(profile => profile.Id.Value).Select(profile => Show(profile)).DefaultIfEmpty("nobody"));

    private static string Show(PlayerProfile? profile) =>
        profile == null ? "none" : $"{profile.Id}:{profile.Name}:{profile.Look}:{profile.Gender}:{profile.Motto}:{(profile.IsOnline ? "online" : "offline")}";
}

/// <summary>Runs the actions that change a player, and shows a player as the plugin knows them, so the tests can check these calls.</summary>
[Command("act")]
public sealed class ActCommand(IPlayers players) : ICommand
{
    public async ValueTask ExecuteAsync(CommandContext context)
    {
        var words = context.Arguments;
        var actions = players.Actions;
        var player = new PlayerId(int.Parse(words[1]));

        try {
            context.Reply(words[0] switch
            {
                "furni" => (await actions.GiveFurniAsync(player, int.Parse(words[2]), int.Parse(words[3]), words[4])).ToString(),
                "look" => (await actions.SetLookAsync(player, words[2], words[3])).ToString(),
                "motto" => await Done(actions.SetMottoAsync(player, words[2])),
                "effect" => await Done(actions.GiveEffectAsync(player, int.Parse(words[2]), Seconds(words[3]))),
                "show" => await Done(actions.ShowEffectAsync(player, int.Parse(words[2]))),
                "pay" => (await actions.GiveCurrencyAsync(player, new Currency(int.Parse(words[2])), int.Parse(words[3]), words[4])).ToString(),
                "charge" => (await actions.TakeCurrencyAsync(player, new Currency(int.Parse(words[2])), int.Parse(words[3]), words[4])).ToString(),
                "kick" => await Done(actions.KickAsync(player, words.Count > 2 ? words[2] : "")),
                "mute" => await Done(actions.MuteAsync(player, Seconds(words[2]))),
                "ban" => await Done(actions.BanAsync(player, Seconds(words[2]), words[3])),
                "bubble" => await Done((players.Find(player) ?? context.Player).BubbleAsync(words[2], words.Count > 3 ? words[3] : "")),
                "delete" => (await actions.DeleteFurniAsync(player, words[2].Split(',', StringSplitOptions.RemoveEmptyEntries).Select(id => new FurniId(int.Parse(id))).ToList())).ToString(),
                "count" => (await players.CountFurniAsync(player, int.Parse(words[2]))).ToString(CultureInfo.InvariantCulture),
                "whois" => players.Find(player) is { } known ? $"{known.Name}:{known.Look}:{known.Gender}:{known.Motto}:idle={known.IsIdle}" : "none",
                _ => "unknown",
            });
        }
        catch (PluginCallException e) {
            context.Reply($"error {e.Error}: {e.Message}");
        }
    }

    private static TimeSpan Seconds(string word) => TimeSpan.FromSeconds(double.Parse(word, CultureInfo.InvariantCulture));

    private static async ValueTask<string> Done(ValueTask call)
    {
        await call;

        return "ok";
    }
}

[Command("keep")]
public sealed class KeepCommand(IStorage storage) : ICommand
{
    public async ValueTask ExecuteAsync(CommandContext context)
    {
        try {
            context.Reply(await RunAsync(context, context.Arguments));
        }
        catch (PluginCallException e) {
            context.Reply($"error {e.Error}: {e.Message}");
        }
    }

    private async ValueTask<string> RunAsync(CommandContext context, IReadOnlyList<string> words)
    {
        var notes = storage.Table<Note>();

        switch (words[0]) {
            case "put":
                await notes.UpsertAsync(NoteOf(context, int.Parse(words[1]), long.Parse(words[2]), words[3]));

                return "ok";
            case "get":
                return await notes.GetAsync(int.Parse(words[1])) is { } found ? Show(found) : "none";
            case "many":
                return Ids(await notes.GetManyAsync(words.Skip(1).Select(word => (object)int.Parse(word))));
            case "range":
                return Ids(await notes.RangeAsync(note => note.Score, long.Parse(words[1]), long.Parse(words[2]), 10, words.Count > 3));
            case "where":
                return Ids(await notes.WhereAsync(note => note.Score, long.Parse(words[1]), 10));
            case "top":
                return Ids(await notes.TopAsync(note => note.Score, int.Parse(words[1])));
            case "count":
                return (await notes.CountAsync()).ToString(CultureInfo.InvariantCulture);
            case "add":
                return (await notes.AddAsync(note => note.Score, long.Parse(words[2]), int.Parse(words[1]))).ToString(CultureInfo.InvariantCulture);
            case "delete":
                return (await notes.DeleteAsync(int.Parse(words[1]))).ToString();
            case "visit":
                return (await storage.Table<Visit>().AddAsync(visit => visit.Times, 1, context.Player.Id, new RoomId(int.Parse(words[1])))).ToString(CultureInfo.InvariantCulture);
            case "both":
                try {
                    await storage.TransactionAsync(async inside =>
                    {
                        await inside.Table<Note>().UpsertAsync(NoteOf(context, int.Parse(words[1]), 1, "first"));
                        await inside.Table<Note>().UpsertAsync(NoteOf(context, int.Parse(words[2]), 2, "second"));

                        if (words.Count > 3) {
                            throw new InvalidOperationException("stop the transaction");
                        }
                    });
                }
                catch (InvalidOperationException) {
                    return "rolled back";
                }

                return "committed";
            case "weights":
                return Ids(await notes.TopAsync(note => note.Weight, 3));
            case "stats":
                var stats = context.Player.Data<Stats>();

                return $"chats={stats.Chats} last={stats.LastText}";
            case "started":
                return KeeperPlugin.StartedWith;
            default:
                return "unknown";
        }
    }

    private static Note NoteOf(CommandContext context, int id, long score, string text) => new()
    {
        Id = id,
        Text = text,
        Score = score,
        Pinned = id % 2 == 0,
        Weight = id + 0.5,
        At = new DateTime(2030, 1, 1, 12, 0, 0, DateTimeKind.Utc).AddDays(id),
        Mood = (Mood)(id % 3),
        Author = context.Player.Id,
    };

    private static string Ids(IEnumerable<Note> notes) => string.Join(",", notes.Select(note => note.Id).DefaultIfEmpty(0));

    private static string Show(Note note) =>
        $"{note.Id}|{note.Text}|{note.Score}|{note.Pinned}|{note.Weight.ToString(CultureInfo.InvariantCulture)}|{note.At:yyyy-MM-ddTHH:mm:ss}{note.At.Kind}|{note.Mood}|{note.Author}";
}
