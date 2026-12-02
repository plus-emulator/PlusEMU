namespace Plus.Plugin.Testing;

/// <summary>
/// A small fake emulator for unit tests. It loads a plugin's classes the way the emulator does, without a server and without a plugin process.
/// A test makes things happen in the hotel and then checks what the plugin did.
/// Plugin code runs on one queue, as in the emulator. Each step of a test returns after the queue is empty.
/// </summary>
public sealed partial class FakeHotel : IAsyncDisposable
{
    private FakeHotel()
    {
    }

    /// <summary>Loads the plugin and starts it. Its commands, handlers, hooks, settings and tables are ready when this returns.</summary>
    public static Task<FakeHotel> StartAsync<TPlugin>(Action<FakeHotelOptions>? configure = null) where TPlugin : PluginBase, new() => throw new NotImplementedException();

    public PluginInfo Plugin => throw new NotImplementedException();

    /// <summary>The object of the plugin's class that derives from <see cref="PluginBase"/>.</summary>
    public PluginBase Instance => throw new NotImplementedException();

    /// <summary>The plugin's own container. A test can take a service of the plugin from it.</summary>
    public IServiceProvider Services => throw new NotImplementedException();

    /// <summary>The plugin's tables, to set up rows before a step or to read them after it.</summary>
    public IStorage Storage => throw new NotImplementedException();

    public IReadOnlyList<LogLine> Log => throw new NotImplementedException();

    public IReadOnlyList<Failure> Failures => throw new NotImplementedException();

    /// <summary>The fake time since the start. Only <see cref="AdvanceAsync"/> moves it.</summary>
    public TimeSpan Now => throw new NotImplementedException();

    /// <summary>Makes a player who exists in the hotel and is offline.</summary>
    public FakePlayer AddPlayer(string name, int? id = null) => throw new NotImplementedException();

    /// <summary>Makes a player and logs them in.</summary>
    public Task<FakePlayer> LoginAsync(string name) => throw new NotImplementedException();

    /// <summary>Logs a player in. The player's data rows are loaded before the plugin hears of the login.</summary>
    public Task LoginAsync(FakePlayer player) => throw new NotImplementedException();

    /// <summary>Logs a player out. A player in a room leaves it first. The player's data rows are saved after the logout event.</summary>
    public Task LogoutAsync(FakePlayer player) => throw new NotImplementedException();

    public Task EnterRoomAsync(FakePlayer player, RoomInfo room) => throw new NotImplementedException();

    public Task LeaveRoomAsync(FakePlayer player) => throw new NotImplementedException();

    /// <summary>
    /// The player says a line in their room. A line that starts with <c>:</c> and names a command of the plugin runs the command,
    /// when the player may use it. Any other line goes to the chat hooks, and then to the chat event when no hook stopped it.
    /// </summary>
    public Task<ChatResult> SayAsync(FakePlayer player, string text, ChatKind kind = ChatKind.Talk) => throw new NotImplementedException();

    /// <summary>The player clicks a tile in their room. The walk hooks are asked first.</summary>
    public Task<WalkResult> WalkAsync(FakePlayer player, Tile target) => throw new NotImplementedException();

    /// <summary>Sends any other event to the plugin, such as <see cref="FurniPlaced"/> or <see cref="AchievementUnlocked"/>.</summary>
    public Task PublishAsync(IPluginEvent e) => throw new NotImplementedException();

    /// <summary>The client part of the plugin is ready for this player. The plugin gets <see cref="ClientPartReady"/>.</summary>
    public Task ClientReadyAsync(FakePlayer player, string version = "1.0.0") => throw new NotImplementedException();

    /// <summary>The client part of a player sends a message. Returns false when the plugin dropped it, as for a message that has no handler.</summary>
    public Task<bool> SendFromClientAsync(FakePlayer player, object message) => throw new NotImplementedException();

    /// <summary>The client part of a player sends a request. Returns the answer, or null when the plugin dropped the request.</summary>
    public Task<TAnswer?> RequestFromClientAsync<TAnswer>(FakePlayer player, object request) where TAnswer : class => throw new NotImplementedException();

    /// <summary>A website runs an RCON command of the plugin.</summary>
    public Task<RconResult> RconAsync(string command, params string[] arguments) => throw new NotImplementedException();

    /// <summary>The owner changes a setting, by its name such as <c>xp_per_chat</c>. The plugin gets <see cref="ISettings{TSettings}.Changed"/>.</summary>
    public Task ChangeSettingAsync(string name, string value) => throw new NotImplementedException();

    /// <summary>The owner changes a text, by its name such as <c>level_up</c>.</summary>
    public void ChangeText(string name, string value) => throw new NotImplementedException();

    /// <summary>Lets fake time pass. Scheduled jobs run and player data is saved at the times they are due.</summary>
    public Task AdvanceAsync(TimeSpan time) => throw new NotImplementedException();

    /// <summary>Stops the plugin as the emulator does before a reload: the plugin stops, then player data is saved.</summary>
    public Task StopAsync() => throw new NotImplementedException();

    public async ValueTask DisposeAsync() => await StopAsync();

    internal TData DataOf<TData>(FakePlayer player) where TData : class, new() => throw new NotImplementedException();

    internal string Declared(string permissionKey) => throw new NotImplementedException();

    internal ValueTask CallAsync(FakePlayer? player, bool online) => throw new NotImplementedException();
}
