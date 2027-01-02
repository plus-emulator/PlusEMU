using Plus.Plugin;

namespace Guide;

#region check
public sealed record TellRoomArguments([Rest] string Text);

[Command("tellroom", Description = "Shows a text to everyone in the room")]
public sealed class TellRoomCommand(IWordFilter filter, IPlayers players) : ICommand<TellRoomArguments>
{
    public async ValueTask ExecuteAsync(CommandContext context, TellRoomArguments arguments)
    {
        var room = context.Player.RoomId;
        var result = await filter.CheckAsync(arguments.Text, room);

        if (result.HasBannedWord) {
            context.Reply("This text has a word that is not allowed.");

            return;
        }

        foreach (var player in players.Online.Where(player => player.RoomId == room)) {
            await player.BubbleAsync($"{context.Player.Name}: {result.Text}");
        }
    }
}
#endregion

#region hide
public sealed class TextBoard(IWordFilter filter)
{
    public async ValueTask ShowAsync(string text, IReadOnlyCollection<IPlayer> readers)
    {
        var hidden = await filter.HideForAsync(text, readers.Select(reader => reader.Id).ToList());

        foreach (var reader in readers) {
            await reader.BubbleAsync(hidden.GetValueOrDefault(reader.Id, text));
        }
    }
}
#endregion
