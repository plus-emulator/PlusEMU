namespace Plus.Plugin.Testing;

public sealed partial class FakeHotel
{
    /// <summary>
    /// Adds a chat command of the hotel, as the emulator has them. <see cref="IPlayer.CommandsAsync"/> lists it together with the commands of the plugin.
    /// An empty permission key lets every player use it. Typing the command in chat does not run it.
    /// </summary>
    public void AddHotelCommand(string name, string usage = "", string description = "", string permission = "") => throw new NotImplementedException();
}
