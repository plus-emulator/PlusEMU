using Plus.Plugin;

namespace Guide;

#region simple
[Command("hello", Description = "Says hello to you")]
public sealed class HelloCommand : ICommand
{
    public ValueTask ExecuteAsync(CommandContext context)
    {
        context.Reply($"Hello, {context.Player.Name}!");

        return ValueTask.CompletedTask;
    }
}
#endregion

#region typed
public sealed record GiveArguments(string Name, int Amount, [Rest] string Note = "");

[Command("givepoints", Description = "Gives points to a player", Permission = Permissions.Give)]
public sealed class GivePointsCommand(IPlayers players, Points points) : ICommand<GiveArguments>
{
    public async ValueTask ExecuteAsync(CommandContext context, GiveArguments arguments)
    {
        if (players.Find(arguments.Name) is not { } target) {
            context.Reply($"{arguments.Name} is not online.");

            return;
        }

        var total = await points.AddAsync(target.Id, arguments.Amount);
        await target.BubbleAsync($"You got {arguments.Amount} points. {arguments.Note}".Trim());
        context.Reply($"{target.Name} has {total} points now.");
    }
}
#endregion

#region list
public sealed record FindArguments(string Start);

[Command("findcommand", Description = "Shows your commands that start with a word")]
public sealed class FindCommandCommand : ICommand<FindArguments>
{
    public async ValueTask ExecuteAsync(CommandContext context, FindArguments arguments)
    {
        var found = (await context.Player.CommandsAsync())
            .Where(command => command.Name.StartsWith(arguments.Start, StringComparison.OrdinalIgnoreCase))
            .Take(10)
            .Select(command => $":{command.Name} {command.Usage}".TrimEnd())
            .ToList();

        context.Reply(found.Count > 0 ? string.Join(", ", found) : $"No command starts with {arguments.Start}.");
    }
}
#endregion
