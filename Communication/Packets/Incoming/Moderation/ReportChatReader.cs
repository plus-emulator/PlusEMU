using System.Collections.Immutable;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Rooms.Chat;

namespace Plus.Communication.Packets.Incoming.Moderation;

/// <summary>The texts of a report. Every list and line from the client has a limit.</summary>
internal static class ReportChatReader
{
    public const int MaxMessageLength = 253;
    private const int MaxChats = 100;

    // The web client sends each chat line as HTML. Its largest growth is a 3-character `[a]` table tab that becomes 79 characters.
    private const int MaxChatLineLength = RoomChatService.MaxMessageLength * 79 / 3;

    public static ImmutableArray<string> ReadChats(IIncomingPacket packet)
    {
        var count = Math.Min(packet.ReadInt(), MaxChats);
        var chats = ImmutableArray.CreateBuilder<string>();

        for (var index = 0; index < count; index++) {
            packet.ReadInt();
            chats.Add(Cut(packet.ReadString(), MaxChatLineLength));
        }

        return chats.ToImmutable();
    }

    public static string ReadMessage(IIncomingPacket packet) => Cut(packet.ReadString(), MaxMessageLength);

    public static string Cut(string text, int length)
    {
        if (text.Length <= length) {
            return text;
        }

        return text[..(char.IsHighSurrogate(text[length - 1]) ? length - 1 : length)];
    }
}
