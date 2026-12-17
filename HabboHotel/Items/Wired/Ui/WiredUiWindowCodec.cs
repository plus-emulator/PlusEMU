using System.Collections.Immutable;
using Plus.HabboHotel.GameClients;

namespace Plus.HabboHotel.Items.Wired.Ui;

/// <summary>The window data block of the UI furni configuration, save and show packets.</summary>
public static class WiredUiWindowCodec
{
    public static void Write(IOutgoingPacket packet, WiredUiWindow window)
    {
        packet.WriteUInteger(BuildersClubItemIds.ToWire(window.FurniId));
        packet.WriteShort((short)window.Type);
        packet.WriteString(window.Group);
        packet.WriteString(window.Title);

        switch (window.Content) {
            case WiredUiNotification notification:
                packet.WriteString(notification.Body);
                packet.WriteString(notification.Primary);
                break;
            case WiredUiWarning warning:
                packet.WriteString(warning.Body);
                packet.WriteString(warning.Primary);
                packet.WriteBoolean(warning.Secondary != null);

                if (warning.Secondary != null) {
                    packet.WriteString(warning.Secondary);
                }

                break;
            case WiredUiConfirmation confirmation:
                packet.WriteString(confirmation.Body);
                packet.WriteString(confirmation.Primary);
                packet.WriteString(confirmation.Secondary);
                break;
            case WiredUiKeyboard keyboard:
                packet.WriteInteger(keyboard.Keys.Length);

                foreach (var key in keyboard.Keys) {
                    packet.WriteInteger(key);
                }

                packet.WriteBoolean(keyboard.BindWasd);
                packet.WriteBoolean(keyboard.Repeat);
                break;
            case WiredUiCutscene cutscene:
                packet.WriteString(cutscene.Id);
                packet.WriteInteger(cutscene.Options.Length);

                foreach (var option in cutscene.Options) {
                    packet.WriteString(option.Id);
                    packet.WriteString(option.Text);
                }

                break;
        }
    }

    /// <summary>
    /// Reads a data block. The content is read in the layout of <paramref name="layout"/>, or of the sent type when it is null.
    /// False when the packet does not hold that layout.
    /// </summary>
    public static bool TryRead(IIncomingPacket packet, WiredUiWindowType? layout, out short sentType, out WiredUiWindow window)
    {
        sentType = -1;
        window = null!;

        try {
            var furniId = BuildersClubItemIds.FromWire(packet.ReadUInt());
            sentType = packet.ReadShort();
            var group = packet.ReadString();
            var title = packet.ReadString();

            if (ReadContent(packet, layout ?? (WiredUiWindowType)sentType) is not { } content) {
                return false;
            }

            window = new(furniId, group, title, content);

            return true;
        }
        catch (Exception error) when (error is ArgumentException or IndexOutOfRangeException or EndOfStreamException) {
            return false;
        }
    }

    private static WiredUiContent? ReadContent(IIncomingPacket packet, WiredUiWindowType type)
    {
        switch (type) {
            case WiredUiWindowType.Notification:
                return new WiredUiNotification(packet.ReadString(), packet.ReadString());
            case WiredUiWindowType.Warning:
                var body = packet.ReadString();
                var primary = packet.ReadString();

                return new WiredUiWarning(body, primary, packet.ReadBool() ? packet.ReadString() : null);
            case WiredUiWindowType.Confirmation:
                return new WiredUiConfirmation(packet.ReadString(), packet.ReadString(), packet.ReadString());
            case WiredUiWindowType.Keyboard:
                var count = packet.ReadInt();

                if (count is < 0 or > WiredUiRules.MaxKeyEntries) {
                    return null;
                }

                var keys = new int[count];

                for (var index = 0; index < count; index++) {
                    keys[index] = packet.ReadInt();
                }

                return new WiredUiKeyboard([.. keys], packet.ReadBool(), packet.ReadBool());
            case WiredUiWindowType.Cutscene:
                var id = packet.ReadString();
                var options = ImmutableArray.CreateBuilder<WiredUiCutsceneOption>();
                var remaining = packet.ReadInt();

                if (remaining < 0) {
                    return null;
                }

                for (; remaining > 0; remaining--) {
                    options.Add(new(packet.ReadString(), packet.ReadString()));
                }

                return new WiredUiCutscene(id, options.ToImmutable());
            default:
                return null;
        }
    }
}
