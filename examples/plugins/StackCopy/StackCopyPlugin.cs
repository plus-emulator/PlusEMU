using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Plus.Plugin;

namespace Examples.StackCopy;

public sealed class StackCopyPlugin : PluginBase
{
    public override void Configure(IPluginBuilder builder)
    {
        builder.Services.AddSingleton<Selections>();
        builder.Services.AddSingleton<StackPaster>();
    }
}

[Settings]
public sealed class StackCopySettings
{
    public int MaxFurniPerStack { get; set; } = 100;
}

[Texts]
public sealed class StackCopyTexts
{
    public string PickSource { get; set; } = "Double-click a furni in the stack that you want to copy.";
    public string PickTarget { get; set; } = "Now click the tile where the copy goes.";
    public string EmptyTile { get; set; } = "There is no furni on that tile any more.";
    public string TooBig { get; set; } = "The stack has more than {0} furni.";
    public string Missing { get; set; } = "You need {0} more furni in your inventory for this stack.";
    public string Placed { get; set; } = "{0} furni placed, {1} not placed.";
}

public enum Step
{
    PickSource,
    PickTarget,
}

public sealed record Selection(RoomId RoomId, Step Step, Tile Source = default);

// Hooks run on several threads at once, and commands run on the plugin's queue.
public sealed class Selections
{
    private readonly ConcurrentDictionary<PlayerId, Selection> _byPlayer = new();

    public Selection? Of(IPlayer player) => _byPlayer.GetValueOrDefault(player.Id);

    public void Set(IPlayer player, Selection selection) => _byPlayer[player.Id] = selection;

    public void Clear(IPlayer player) => _byPlayer.TryRemove(player.Id, out _);
}

[Command("copystack", Description = "Copies a stack of furni with furni from your inventory", Permission = "stackcopy.use")]
public sealed class CopyStackCommand(Selections selections, ITexts<StackCopyTexts> texts) : ICommand
{
    public ValueTask ExecuteAsync(CommandContext context)
    {
        if (context.Player.RoomId is { } roomId) {
            selections.Set(context.Player, new Selection(roomId, Step.PickSource));
            context.Reply(texts.Value.PickSource);
        }

        return ValueTask.CompletedTask;
    }
}

public sealed class StackPicker(Selections selections, StackPaster paster, IPluginQueue queue, ITexts<StackCopyTexts> texts)
    : IHook<FurniUsing>, IHook<PlayerWalkRequested>
{
    public void Handle(FurniUsing e)
    {
        if (selections.Of(e.Player) is { Step: Step.PickSource } selection && selection.RoomId == e.RoomId) {
            selections.Set(e.Player, selection with { Step = Step.PickTarget, Source = e.Furni.Tile });
            e.Cancel();
            queue.Post(_ => e.Player.WhisperAsync(texts.Value.PickTarget));
        }
    }

    public void Handle(PlayerWalkRequested e)
    {
        if (selections.Of(e.Player) is { Step: Step.PickTarget } selection && selection.RoomId == e.RoomId) {
            selections.Clear(e.Player);
            e.Cancel();
            queue.Post(_ => paster.PasteAsync(e.Player, selection.RoomId, selection.Source, e.Target));
        }
    }
}

public sealed class StackPaster(IRooms rooms, IPlayers players, ISettings<StackCopySettings> settings, ITexts<StackCopyTexts> texts)
{
    public async ValueTask PasteAsync(IPlayer player, RoomId roomId, Tile source, Tile target)
    {
        if (await rooms.SnapshotAsync(roomId) is not { } room) {
            return;
        }

        var stack = room.Furni.Where(furni => furni.Tile == source).OrderBy(furni => furni.Height).ToList();

        if (stack.Count == 0) {
            await player.WhisperAsync(texts.Value.EmptyTile);

            return;
        }

        if (stack.Count > settings.Value.MaxFurniPerStack) {
            await player.WhisperAsync(string.Format(texts.Value.TooBig, settings.Value.MaxFurniPerStack));

            return;
        }

        var missing = 0;

        foreach (var kind in stack.GroupBy(furni => furni.DefinitionId)) {
            missing += Math.Max(0, kind.Count() - await players.CountFurniAsync(player.Id, kind.Key));
        }

        if (missing > 0) {
            await player.WhisperAsync(string.Format(texts.Value.Missing, missing));

            return;
        }

        var lift = HeightOf(room, target) - HeightOf(room, source);
        var copies = stack.Select(furni => new FurniToPlace(furni.DefinitionId, target, furni.Rotation, furni.State, furni.Height + lift)).ToList();
        var result = await rooms.PlaceAsync(roomId, player.Id, copies);
        await player.WhisperAsync(string.Format(texts.Value.Placed, result.Done, result.Failures.Count));
    }

    private static double HeightOf(RoomSnapshot room, Tile tile) => room.Tiles.FirstOrDefault(info => info.Tile == tile)?.Height ?? 0;
}

public sealed class ForgetSelection(Selections selections) : IEventHandler<PlayerLeftRoom>
{
    public ValueTask HandleAsync(PlayerLeftRoom e, EventContext context)
    {
        selections.Clear(e.Player);

        return ValueTask.CompletedTask;
    }
}
