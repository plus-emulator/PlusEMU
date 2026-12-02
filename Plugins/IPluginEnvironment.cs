using Plus.Plugin.Protocol;
using Plus.Plugins.Storage;

namespace Plus.Plugins;

internal sealed record PluginCommand(string Name, string Description, string Usage, string Permission);

/// <summary>How a call of a plugin ended in the hotel. The text is for the plugin author and names nothing of the emulator's inside.</summary>
internal readonly record struct CallOutcome(CallStatus Status, string Text = "")
{
    public static implicit operator CallOutcome(CallStatus status) => new(status);
}

/// <summary>
/// What plugins can reach in the hotel. The plugin manager talks to the game only through this,
/// so it can be tested without a running hotel.
/// </summary>
internal interface IPluginEnvironment
{
    /// <summary>Adds a chat command for a plugin. Returns false with a reason when the name is taken.</summary>
    bool TryAddCommand(string pluginId, PluginCommand command, out string error);

    void RemoveCommand(string pluginId, string name);

    /// <summary>Returns the value the owner set, or stores the default and returns it.</summary>
    string EnsureSetting(string key, string defaultValue);

    string EnsureText(string key, string defaultValue);

    CallStatus Whisper(int playerId, string text);
    CallStatus Alert(int playerId, string text);

    void Log(string pluginId, PluginLogLevel level, string message);

    /// <summary>
    /// Gives the players who are online right now to <paramref name="use"/>. No event about a player is sent while it runs,
    /// so the list and the events after it fit together.
    /// </summary>
    void WithOnlinePlayers(Action<IReadOnlyList<PlayerSnapshot>> use) => use([]);

    /// <summary>Gives currency to a player, or takes it with a negative amount. Works for a player who is offline too.</summary>
    /// <param name="type">The currency number of the client: -1 credits, 0 duckets, 5 diamonds.</param>
    Task<CallOutcome> ChangeCurrencyAsync(int playerId, int type, int amount) => Task.FromResult<CallOutcome>(CallStatus.Unavailable);

    Task<CallOutcome> ChangeBadgeAsync(int playerId, string badge, bool take) => Task.FromResult<CallOutcome>(CallStatus.Unavailable);

    /// <summary>The public data of players, by id or by name. A player who does not exist has no entry.</summary>
    Task<IReadOnlyList<PlayerProfileRow>> ProfilesAsync(IReadOnlyList<int> ids, string name) => Task.FromResult<IReadOnlyList<PlayerProfileRow>>([]);

    /// <summary>Makes the plugin's own permission keys known to the hotel, so the owner can give them to ranks.</summary>
    void RegisterKeys(string pluginId, IReadOnlyList<(string Key, string Description)> keys)
    {
    }

    /// <summary>Which of these keys a player has, and the number of each number key that the player's ranks set. A player who is not online has none.</summary>
    PlayerRightsRow RightsOf(int playerId, IReadOnlyList<string> keys, IReadOnlyList<string> numberKeys) => new(playerId, [], []);

    /// <summary>Raised with the player id when the rights of a player who is online changed.</summary>
    event Action<int>? RightsChanged
    {
        add { }
        remove { }
    }

    /// <summary>Writes down what a plugin gave, took or did to a player, so the owner can see which plugin did what.</summary>
    void Audit(string pluginId, string text)
    {
    }

    /// <summary>Sends a named message to the client of a player. False when the player is not online.</summary>
    bool SendToClient(int playerId, string name, int request, ReadOnlyMemory<byte> body) => false;

    /// <summary>The tables of plugins, or null in a hotel that gives plugins no storage.</summary>
    IPluginStorage? Storage => null;
}

internal interface IPluginChild : IDisposable
{
    /// <summary>Bytes that the plugin process sends.</summary>
    Stream FromChild { get; }

    /// <summary>Bytes for the plugin process.</summary>
    Stream ToChild { get; }

    int ProcessId { get; }
    bool HasExited { get; }

    /// <summary>The memory the process uses right now, in bytes. 0 when it is not known.</summary>
    long MemoryBytes { get; }

    /// <summary>A line that the process wrote to its console.</summary>
    event Action<string>? Output
    {
        add { }
        remove { }
    }

    /// <summary>Raised when the process has ended, for any reason.</summary>
    event Action? Exited
    {
        add { }
        remove { }
    }

    void Kill();
}

internal interface IPluginProcessLauncher
{
    IPluginChild Start(string group, PluginOptions options);
}
