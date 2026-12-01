using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Plus.Plugin;

namespace Examples.StackCopy;

[PermissionKey("stackcopy.use", Description = "May copy stacks of furni in rooms where they have rights")]
public sealed class StackCopyPlugin : PluginBase
{
    public override void Configure(IPluginBuilder builder) => builder.Services.AddSingleton<Selections>();
}

[Settings]
public sealed class StackCopySettings
{
    public int MaxFurniPerStack { get; set; } = 150;
}

[Texts]
public sealed class StackCopyTexts
{
    public string PickSource { get; set; } = "Double-click a furni in the stack that you want to copy.";
    public string PickTarget { get; set; } = "Now click the tile where the copy goes.";
    public string Ready { get; set; } = "Say :pastestack to place the copy with furni from your inventory.";
    public string NothingPicked { get; set; } = "Say :copystack first.";
    public string EmptyTile { get; set; } = "There is no furni on that tile any more.";
    public string TooBig { get; set; } = "The stack has more than {0} furni.";
    public string Placed { get; set; } = "{0} furni placed, {1} not placed.";
}

public enum Step
{
    PickSource,
    PickTarget,
    Ready,
}

public sealed record Selection(RoomId RoomId, Step Step, Tile Source = default, Tile Target = default);

// Hooks run on several threads at once, and commands run on the plugin's queue.
public sealed class Selections
{
    private readonly ConcurrentDictionary<PlayerId, Selection> _byPlayer = new();

    public Selection? Of(IPlayer player) => _byPlayer.GetValueOrDefault(player.Id);

    public void Set(IPlayer player, Selection selection) => _byPlayer[player.Id] = selection;

    public void Clear(IPlayer player) => _byPlayer.TryRemove(player.Id, out _);
}

[Command("copystack", Description = "Starts to copy a stack of furni", Permission = "stackcopy.use")]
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

public sealed class StackPicker(Selections selections, ITexts<StackCopyTexts> texts) : IHook<FurniUsing>, IHook<PlayerWalkRequested>
{
    public void Handle(FurniUsing e)
    {
        if (selections.Of(e.Player) is { Step: Step.PickSource } selection && selection.RoomId == e.RoomId) {
            selections.Set(e.Player, selection with { Step = Step.PickTarget, Source = e.Furni.Tile });
            e.Cancel(texts.Value.PickTarget);
        }
    }

    public void Handle(PlayerWalkRequested e)
    {
        if (selections.Of(e.Player) is { Step: Step.PickTarget } selection && selection.RoomId == e.RoomId) {
            selections.Set(e.Player, selection with { Step = Step.Ready, Target = e.Target });
            e.Cancel(texts.Value.Ready);
        }
    }
}

[Command("pastestack", Description = "Places a copy of the stack you picked", Permission = "stackcopy.use")]
public sealed class PasteStackCommand(Selections selections, IRooms rooms, ISettings<StackCopySettings> settings, ITexts<StackCopyTexts> texts) : ICommand
{
    public async ValueTask ExecuteAsync(CommandContext context)
    {
        if (selections.Of(context.Player) is not { Step: Step.Ready } selection || context.Player.RoomId != selection.RoomId) {
            context.Reply(texts.Value.NothingPicked);

            return;
        }

        var room = await rooms.SnapshotAsync(selection.RoomId);
        var stack = room?.Furni.Where(furni => furni.Tile == selection.Source).OrderBy(furni => furni.Height).ToList() ?? [];

        if (stack.Count == 0) {
            context.Reply(texts.Value.EmptyTile);

            return;
        }

        if (stack.Count > settings.Value.MaxFurniPerStack) {
            context.Reply(string.Format(texts.Value.TooBig, settings.Value.MaxFurniPerStack));

            return;
        }

        var inventoryItemIds = await FindInInventoryAsync(context.Player.Id, stack);
        var copies = stack.Select((furni, i) => new FurniToPlace(inventoryItemIds[i], selection.Target, furni.Rotation, furni.State)).ToList();
        var result = await rooms.PlaceAsync(selection.RoomId, context.Player.Id, copies);

        selections.Clear(context.Player);
        context.Reply(string.Format(texts.Value.Placed, result.Done, result.Failures.Count));
    }

    private static ValueTask<IReadOnlyList<int>> FindInInventoryAsync(PlayerId playerId, IReadOnlyList<FurniInfo> stack) =>
        throw new NotSupportedException("The SDK has no call that reads the inventory of a player.");
}

public sealed class ForgetSelection(Selections selections) : IEventHandler<PlayerLeftRoom>
{
    public ValueTask HandleAsync(PlayerLeftRoom e, EventContext context)
    {
        selections.Clear(e.Player);

        return ValueTask.CompletedTask;
    }
}
