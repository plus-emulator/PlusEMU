namespace Plus.Plugin.Testing;

public sealed partial class FakeHotel
{
    private readonly Dictionary<string, (CommandInfo Command, string Permission)> _hotelCommands = new(StringComparer.Ordinal);

    /// <summary>
    /// Adds a chat command of the hotel, as the emulator has them. <see cref="IPlayer.CommandsAsync"/> lists it together with the commands of the plugin.
    /// An empty permission key lets every player use it. Typing the command in chat does not run it.
    /// </summary>
    public void AddHotelCommand(string name, string usage = "", string description = "", string permission = "") =>
        _hotelCommands[name] = (new(name, usage, description), permission);

    internal IReadOnlyList<CommandInfo> CommandsFor(FakePlayer player) =>
        _hotelCommands.Values.Where(hotel => MayUse(player, hotel.Permission)).Select(hotel => hotel.Command)
            .Concat(_commands.Values.Where(command => !_hotelCommands.ContainsKey(command.Name) && MayUse(player, command.Attribute.Permission))
                .Select(command => new CommandInfo(command.Name, command.Usage, command.Attribute.Description)))
            .OrderBy(command => command.Name, StringComparer.Ordinal)
            .ToArray();

    private static bool MayUse(FakePlayer player, string permission) => permission.Length == 0 || player.HasKey(permission);
}
