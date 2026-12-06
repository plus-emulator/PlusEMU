using System.Diagnostics.CodeAnalysis;
using Plus.HabboHotel.GameClients;

namespace Plus.HabboHotel.Rooms.Chat.Commands;

public interface ICommandManager
{
    /// <summary>
    /// Request the text to parse and check for commands that need to be executed.
    /// </summary>
    /// <param name="session">Session calling this method.</param>
    /// <param name="message">The message to parse.</param>
    /// <returns>True if parsed or false if not.</returns>
    Task<bool> Parse(GameClient session, string message);

    /// <summary>
    /// Registers a Chat Command.
    /// </summary>
    /// <param name="commandText">Text to type for this command.</param>
    /// <param name="command">The command to execute.</param>
    void Register(string commandText, ICommandBase command);

    /// <summary>Adds a command while the hotel runs. Returns false when a command with this key exists.</summary>
    bool TryRegister(ICommandBase command) => false;

    /// <summary>Removes a command that <see cref="TryRegister"/> added. Returns false when the key belongs to another command.</summary>
    bool Unregister(ICommandBase command) => false;

    /// <summary>The commands that the session may use, sorted by key: those with an empty permission key and those with a key that the player's rank has.</summary>
    IReadOnlyList<ICommandBase> CommandsFor(GameClient session) => [];

    void LogCommand(int userId, string data, string? machineId);
    bool TryGetCommand(string command, [NotNullWhen(true)] out ICommandBase? chatCommand);
}
