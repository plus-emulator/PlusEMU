# Commands

A command is a chat line that starts with `:`, such as `:hello`. Mark a class with `[Command]` and implement `ICommand`.

<!-- sample: docs/plugins/authors/samples/Guide/Commands.cs#simple -->
```csharp
[Command("hello", Description = "Says hello to you")]
public sealed class HelloCommand : ICommand
{
    public ValueTask ExecuteAsync(CommandContext context)
    {
        context.Reply($"Hello, {context.Player.Name}!");

        return ValueTask.CompletedTask;
    }
}
```

`context.Reply` whispers a text to the player who used the command. `context.Player` is that player, and `context.Arguments` has the words after the command.

## Typed arguments

Implement `ICommand<TArguments>` with a record. The SDK reads the words after the command into the record, in order:

<!-- sample: docs/plugins/authors/samples/Guide/Commands.cs#typed -->
```csharp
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
```

- A parameter can be a `string`, a number type, a `bool` or an enum.
- A parameter with a default value may be left out.
- `[Rest]` on the last `string` parameter takes the rest of the line.
- When the words do not fit, the SDK whispers the usage and does not run the command. For the sample this is `Use it like this: :givepoints <name> <amount> [note]`.

## Who may use a command

`Permission = Permissions.Give` gives the command a permission key. Only players whose rank has that key can use it. For other players the line is normal chat. The key is declared by the command alone; it needs no `[PermissionKey]`. See [Permission keys](permission-keys.md).

A command without `Permission` is open to every player.

## The commands a player may use

`IPlayer.CommandsAsync()` lists the chat commands that the player may use, sorted by name. It is the same list that the chat command `:commands` shows: the commands of the hotel and of every plugin, with the same permission rule. Use it to help a player find a command.

<!-- sample: docs/plugins/authors/samples/Guide/Commands.cs#list -->
```csharp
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
```

- Each `CommandInfo` has `Name` without the colon, `Usage` with the words after the command as the hotel writes them, and `Description`. `Usage` and `Description` may be empty.
- The list is empty when the player is offline.
- It is a call to the hotel, so a hook cannot use it.
- It needs SDK 1.2, so a plugin that uses it needs `"sdk": "1.2"` in `plugin.json`.

## Rules

- A command name has 1 to 32 lower-case letters, digits and underscores. The SDK makes the name lower case.
- A plugin cannot take the name of a command of the hotel or of another plugin. Such a command is not added, and the plugin log says why. The rest of the plugin runs.
- A player uses a command in a room.
- When the command throws, the player gets "Something went wrong with this command." and the error goes to the log.

## Test a command

The fake hotel runs a command when a player says it:

<!-- sample: docs/plugins/authors/samples/Guide.Tests/GuideTests.cs#command -->
```csharp
[Fact]
public async Task GivePointsNeedsItsKeyAndTypedArguments()
{
    await using var hotel = await FakeHotel.StartAsync<GuidePlugin>(options => options.Settings["daily_gift"] = "false");
    var staff = await hotel.LoginAsync("Staff");
    var ann = await hotel.LoginAsync("Ann");
    await hotel.EnterRoomAsync(staff, Lobby);

    // Without the key, the line is normal chat.
    Assert.Equal(ChatOutcome.Shown, (await hotel.SayAsync(staff, ":givepoints Ann 5")).Outcome);

    staff.Grant("guide.give");
    await hotel.SayAsync(staff, ":givepoints Ann five");
    await hotel.SayAsync(staff, ":givepoints Ann 5 well done");

    Assert.Equal("Use it like this: :givepoints <name> <amount> [note]", staff.Whispers[^2]);
    Assert.Equal("Ann has 5 points now.", staff.Whispers[^1]);
    Assert.Equal("You got 5 points. well done", ann.Bubbles[^1].Text);
}
```

The fake hotel has no commands of its own. Add them with `hotel.AddHotelCommand(name, usage, description, permission)`, and `CommandsAsync` lists them together with the commands of the plugin. See [Testing](testing.md#set-up-a-test).
