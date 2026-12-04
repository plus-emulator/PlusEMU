using Microsoft.Extensions.DependencyInjection;
using Plus.Plugin;

namespace Examples.Wardrobe;

public sealed class WardrobePlugin : PluginBase
{
    public override void Configure(IPluginBuilder builder) => builder.Services.AddSingleton<Looks>();
}

public static class Permissions
{
    [PermissionKey(Description = "How many looks a player may save", HasNumber = true)]
    public const string MaxLooks = "wardrobe.max_looks";

    public const string Use = "wardrobe.use";
}

[Table("looks")]
public sealed class SavedLook
{
    [Key(0)]
    [Index]
    public PlayerId PlayerId { get; set; }

    [Key(1)]
    [MaxLength(Looks.LongestName)]
    public string Name { get; set; } = "";

    [MaxLength(1024)]
    public string Look { get; set; } = "";

    [MaxLength(1)]
    public string Gender { get; set; } = "";
}

[Settings]
public sealed class WardrobeSettings
{
    public int MaxLooksWithoutRankNumber { get; set; } = 10;
}

[Texts]
public sealed class WardrobeTexts
{
    public string Saved { get; set; } = "Your look is saved as {name}.";
    public string Full { get; set; } = "You can save {max} looks. Delete one first.";
    public string Unknown { get; set; } = "You have no look with the name {name}.";
    public string BadName { get; set; } = "A look name has 1 to {max} characters.";
    public string NotOwned { get; set; } = "You do not own all clothes of the look {name}.";
    public string Deleted { get; set; } = "The look {name} is deleted.";
    public string List { get; set; } = "Your looks ({count} of {max}): {names}";
}

public sealed record LookName([Rest] string Name);

public sealed class Looks(IStorage storage, ISettings<WardrobeSettings> settings)
{
    public const int LongestName = 32;

    /// <summary>A query returns at most 1,000 rows.</summary>
    private const int MostRows = 1000;

    public ITable<SavedLook> Table => storage.Table<SavedLook>();

    public int MaxFor(IPlayer player) => player.Number(Permissions.MaxLooks, settings.Value.MaxLooksWithoutRankNumber);

    public ValueTask<IReadOnlyList<SavedLook>> OfAsync(IPlayer player) =>
        Table.WhereAsync(look => look.PlayerId, player.Id, Math.Clamp(MaxFor(player) + 1, 1, MostRows));

    /// <summary>The name as it is stored, or null when it is empty or too long for the key column.</summary>
    public static string? Key(LookName name)
    {
        var key = name.Name.Trim().ToLowerInvariant();

        return key.Length is > 0 and <= LongestName ? key : null;
    }
}

[Command("savelook", Description = "Saves your look under a name", Permission = Permissions.Use)]
public sealed class SaveLookCommand(Looks looks, ITexts<WardrobeTexts> texts) : ICommand<LookName>
{
    public async ValueTask ExecuteAsync(CommandContext context, LookName arguments)
    {
        var player = context.Player;

        if (Looks.Key(arguments) is not { } name) {
            context.Reply(texts.Value.BadName.Format(new { max = Looks.LongestName }));

            return;
        }

        if (await looks.Table.GetAsync(player.Id, name) == null && (await looks.OfAsync(player)).Count >= looks.MaxFor(player)) {
            context.Reply(texts.Value.Full.Format(new { max = looks.MaxFor(player) }));

            return;
        }

        await looks.Table.UpsertAsync(new SavedLook { PlayerId = player.Id, Name = name, Look = player.Look, Gender = player.Gender });
        context.Reply(texts.Value.Saved.Format(new { name }));
    }
}

[Command("wearlook", Description = "Puts on a look you saved", Permission = Permissions.Use)]
public sealed class WearLookCommand(Looks looks, IPlayers players, ITexts<WardrobeTexts> texts) : ICommand<LookName>
{
    public async ValueTask ExecuteAsync(CommandContext context, LookName arguments)
    {
        if (Looks.Key(arguments) is not { } name) {
            context.Reply(texts.Value.BadName.Format(new { max = Looks.LongestName }));

            return;
        }

        if (await looks.Table.GetAsync(context.Player.Id, name) is not { } saved) {
            context.Reply(texts.Value.Unknown.Format(new { name }));

            return;
        }

        if (!await players.Actions.SetLookAsync(context.Player.Id, saved.Look, saved.Gender)) {
            context.Reply(texts.Value.NotOwned.Format(new { name }));
        }
    }
}

[Command("deletelook", Description = "Deletes a look you saved", Permission = Permissions.Use)]
public sealed class DeleteLookCommand(Looks looks, ITexts<WardrobeTexts> texts) : ICommand<LookName>
{
    public async ValueTask ExecuteAsync(CommandContext context, LookName arguments)
    {
        if (Looks.Key(arguments) is not { } name) {
            context.Reply(texts.Value.BadName.Format(new { max = Looks.LongestName }));

            return;
        }

        var deleted = await looks.Table.DeleteAsync(context.Player.Id, name);
        context.Reply((deleted ? texts.Value.Deleted : texts.Value.Unknown).Format(new { name }));
    }
}

[Command("looks", Description = "Lists the looks you saved", Permission = Permissions.Use)]
public sealed class ListLooksCommand(Looks looks, ITexts<WardrobeTexts> texts) : ICommand
{
    public async ValueTask ExecuteAsync(CommandContext context)
    {
        var saved = await looks.OfAsync(context.Player);
        var names = string.Join(", ", saved.Select(look => look.Name));
        context.Reply(texts.Value.List.Format(new { count = saved.Count, max = looks.MaxFor(context.Player), names }));
    }
}
