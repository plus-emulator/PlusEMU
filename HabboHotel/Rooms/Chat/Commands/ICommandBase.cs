using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Rooms.Chat.Commands;

[Singleton]
public interface ICommandBase
{
    string Key { get; }
    string Parameters { get; }
    string Description { get; }

    /// <summary>The permission key a player needs for this command. An empty key lets every player use it.</summary>
    string Permission => "command." + Key;
}
