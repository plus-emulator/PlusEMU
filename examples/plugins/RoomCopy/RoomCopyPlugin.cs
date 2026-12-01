using Plus.Plugin;

namespace Examples.RoomCopy;

[PermissionKey("roomcopy.use", Description = "May copy the room they are in for any player")]
public sealed class RoomCopyPlugin : PluginBase;

[Texts]
public sealed class RoomCopyTexts
{
    public string NotInRoom { get; set; } = "Go to the room that you want to copy first.";
    public string NoSuchPlayer { get; set; } = "There is no player with the name {0}.";
    public string CopyName { get; set; } = "{0} (copy)";
    public string Copied { get; set; } = "The room is copied for {0}. You are on your way there now.";
    public string Failed { get; set; } = "The room could not be copied: {0}";
}

[Command("copyroom", Description = "Copies this room to a new room for a player", Permission = "roomcopy.use")]
public sealed class CopyRoomCommand(IRooms rooms, IPlayers players, ITexts<RoomCopyTexts> texts) : ICommand<CopyRoomCommand.Arguments>
{
    public sealed record Arguments(string Owner = "", [Rest] string Name = "");

    public async ValueTask ExecuteAsync(CommandContext context, Arguments arguments)
    {
        if (context.Player.RoomId is not { } roomId || await rooms.FindAsync(roomId) is not { } room) {
            context.Reply(texts.Value.NotInRoom);

            return;
        }

        var ownerName = arguments.Owner.Length > 0 ? arguments.Owner : context.Player.Name;

        if (await players.ProfileAsync(ownerName) is not { } owner) {
            context.Reply(string.Format(texts.Value.NoSuchPlayer, ownerName));

            return;
        }

        var name = arguments.Name.Length > 0 ? arguments.Name : string.Format(texts.Value.CopyName, room.Name);

        try {
            var copyId = await rooms.CopyAsync(roomId, new RoomCopyOptions(owner.Id, name, WithFurni: true));
            context.Reply(string.Format(texts.Value.Copied, owner.Name));
            await rooms.SendPlayerAsync(context.Player.Id, copyId);
        }
        catch (PluginCallException e) {
            context.Reply(string.Format(texts.Value.Failed, e.Message));
        }
    }
}
