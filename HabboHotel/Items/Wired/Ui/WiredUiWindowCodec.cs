using Plus.HabboHotel.GameClients;

namespace Plus.HabboHotel.Items.Wired.Ui;

/// <summary>The window data block of the UI furni configuration, save and show packets.</summary>
public static class WiredUiWindowCodec
{
    public static void Write(IOutgoingPacket packet, WiredUiWindow window) => throw new NotImplementedException();

    /// <summary>
    /// Reads a data block. The content is read in the layout of <paramref name="layout"/>, or of the sent type when it is null.
    /// False when the packet does not hold that layout.
    /// </summary>
    public static bool TryRead(IIncomingPacket packet, WiredUiWindowType? layout, out short sentType, out WiredUiWindow window) =>
        throw new NotImplementedException();
}
