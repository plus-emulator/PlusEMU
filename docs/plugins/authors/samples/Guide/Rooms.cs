using Plus.Plugin;

namespace Guide;

#region pickup
[Command("pickupmine", Description = "Picks up your furni in this room")]
public sealed class PickUpMineCommand(IRooms rooms) : ICommand
{
    public async ValueTask ExecuteAsync(CommandContext context)
    {
        if (context.Player.RoomId is not { } roomId || await rooms.SnapshotAsync(roomId) is not { } room) {
            context.Reply("Go into a room first.");

            return;
        }

        // A batch has at most 100 furni.
        var mine = room.Furni.Where(furni => furni.OwnerId == context.Player.Id).Select(furni => furni.Id).Take(100).ToList();

        if (mine.Count == 0) {
            context.Reply("You have no furni in this room.");

            return;
        }

        var result = await rooms.PickUpAsync(roomId, context.Player.Id, mine);
        context.Reply($"Picked up {result.Done} furni.");

        foreach (var failure in result.Failures) {
            context.Reply(failure);
        }
    }
}
#endregion

#region copy
public sealed record CopyArguments([Rest] string Name);

[Command("copyroom", Description = "Copies this room for you", Permission = Permissions.CopyRoom)]
public sealed class CopyRoomCommand(IRooms rooms) : ICommand<CopyArguments>
{
    public async ValueTask ExecuteAsync(CommandContext context, CopyArguments arguments)
    {
        if (context.Player.RoomId is not { } roomId) {
            context.Reply("Go into a room first.");

            return;
        }

        var copy = await rooms.CopyAsync(roomId, new(context.Player.Id, arguments.Name, WithFurni: true));
        context.Reply($"Your copy has {copy.FurniCopied} furni. {copy.FurniLeftOut} furni were left out.");
        await rooms.SendPlayerAsync(context.Player.Id, copy.Room);
    }
}
#endregion

#region directory
[Command("guidelamp", Description = "Gives you a guide lamp once")]
public sealed class GuideLampCommand(IFurniDirectory directory, IPlayers players) : ICommand
{
    public async ValueTask ExecuteAsync(CommandContext context)
    {
        if (await directory.FindAsync("guide_lamp") is not { } lamp) {
            context.Reply("This hotel has no guide lamp.");

            return;
        }

        var result = await players.Actions.GiveFurniAsync(context.Player.Id, lamp.Id, 1, OnceKey.Forever($"guide-lamp:{context.Player.Id}"));
        context.Reply(result == GrantResult.Done ? "A lamp is in your inventory." : "You got your lamp before.");
    }
}
#endregion

#region crowd
[Command("crowd", Description = "Fills the room with avatars that walk and talk, or clears them")]
public sealed class CrowdCommand(IRooms rooms) : ICommand<CrowdCommand.Words>
{
    public sealed record Words(string Amount);

    public async ValueTask ExecuteAsync(CommandContext context, Words words)
    {
        if (context.Player.RoomId is not { } roomId) {
            context.Reply("Go into a room first.");

            return;
        }

        if (words.Amount == "clear") {
            context.Reply($"{await rooms.RemoveTemporaryAvatarsAsync(roomId)} avatars left.");

            return;
        }

        // A batch has at most 100 avatars. An empty look gives a random look.
        var amount = int.TryParse(words.Amount, out var asked) ? Math.Clamp(asked, 1, 100) : 10;
        var crowd = await rooms.AddTemporaryAvatarsAsync(roomId, [.. Enumerable.Range(1, amount).Select(n => new TemporaryAvatar($"Guest{n}"))]);
        await rooms.OrderTemporaryAvatarsAsync(roomId, [.. crowd.Select(avatar => new TemporaryAvatarOrder(avatar) { WalkTo = new(3, 3), Say = "Hello!" })]);
        context.Reply($"{crowd.Count} avatars came in.");
    }
}
#endregion
