using Microsoft.Extensions.DependencyInjection;
using Plus.Plugin;

namespace Examples.Wardrobe;

[PermissionKey("wardrobe.use", Description = "May save and wear looks")]
[PermissionKey("wardrobe.max_looks", Description = "How many looks a player may save", HasNumber = true)]
public sealed class WardrobePlugin : PluginBase
{
    public override void Configure(IPluginBuilder builder) => builder.Services.AddSingleton<Looks>();
}

[Table("looks")]
public sealed class SavedLook
{
    [Key]
    [Index]
    public PlayerId PlayerId { get; set; }

    [Key]
    [MaxLength(32)]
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
    public string Saved { get; set; } = "Your look is saved as {0}.";
    public string Full { get; set; } = "You can save {0} looks. Delete one first.";
    public string Unknown { get; set; } = "You have no look with the name {0}.";
    public string NotOwned { get; set; } = "You do not own all clothes of the look {0}.";
    public string Deleted { get; set; } = "The look {0} is deleted.";
    public string List { get; set; } = "Your looks ({0} of {1}): {2}";
}

public sealed record LookName([Rest] string Name);

public sealed class Looks(IStorage storage, ISettings<WardrobeSettings> settings)
{
    public ITable<SavedLook> Table => storage.Table<SavedLook>();

    public int MaxFor(IPlayer player) => player.Number("wardrobe.max_looks", settings.Value.MaxLooksWithoutRankNumber);

    public ValueTask<IReadOnlyList<SavedLook>> OfAsync(IPlayer player) =>
        Table.RangeAsync(look => look.PlayerId, player.Id, player.Id, MaxFor(player) + 1);

    public static string Key(LookName name) => name.Name.Trim().ToLowerInvariant();
}

[Command("savelook", Description = "Saves your look under a name", Permission = "wardrobe.use")]
public sealed class SaveLookCommand(Looks looks, ITexts<WardrobeTexts> texts) : ICommand<LookName>
{
    public async ValueTask ExecuteAsync(CommandContext context, LookName arguments)
    {
        var player = context.Player;
        var name = Looks.Key(arguments);

        if (await looks.Table.GetAsync(player.Id, name) == null && (await looks.OfAsync(player)).Count >= looks.MaxFor(player)) {
            context.Reply(string.Format(texts.Value.Full, looks.MaxFor(player)));

            return;
        }

        await looks.Table.UpsertAsync(new SavedLook { PlayerId = player.Id, Name = name, Look = player.Look, Gender = player.Gender });
        context.Reply(string.Format(texts.Value.Saved, name));
    }
}

[Command("wearlook", Description = "Puts on a look you saved", Permission = "wardrobe.use")]
public sealed class WearLookCommand(Looks looks, IPlayers players, ITexts<WardrobeTexts> texts) : ICommand<LookName>
{
    public async ValueTask ExecuteAsync(CommandContext context, LookName arguments)
    {
        var name = Looks.Key(arguments);

        if (await looks.Table.GetAsync(context.Player.Id, name) is not { } saved) {
            context.Reply(string.Format(texts.Value.Unknown, name));

            return;
        }

        try {
            await players.Actions.SetLookAsync(context.Player.Id, saved.Look, saved.Gender);
        }
        catch (PluginCallException e) when (e.Error == CallError.Invalid) {
            context.Reply(string.Format(texts.Value.NotOwned, name));
        }
    }
}

[Command("deletelook", Description = "Deletes a look you saved", Permission = "wardrobe.use")]
public sealed class DeleteLookCommand(Looks looks, ITexts<WardrobeTexts> texts) : ICommand<LookName>
{
    public async ValueTask ExecuteAsync(CommandContext context, LookName arguments)
    {
        var name = Looks.Key(arguments);
        var deleted = await looks.Table.DeleteAsync(context.Player.Id, name);
        context.Reply(string.Format(deleted ? texts.Value.Deleted : texts.Value.Unknown, name));
    }
}

[Command("looks", Description = "Lists the looks you saved", Permission = "wardrobe.use")]
public sealed class ListLooksCommand(Looks looks, ITexts<WardrobeTexts> texts) : ICommand
{
    public async ValueTask ExecuteAsync(CommandContext context)
    {
        var saved = await looks.OfAsync(context.Player);
        var names = string.Join(", ", saved.Select(look => look.Name));
        context.Reply(string.Format(texts.Value.List, saved.Count, looks.MaxFor(context.Player), names));
    }
}
