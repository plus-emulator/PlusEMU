using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Rooms.Chat.Filter;
using Plus.HabboHotel.Users;
using Plus.Utilities;

namespace Plus.HabboHotel.Rooms;

internal static class StickyNote
{
    // A note keeps the 500 characters its editor takes.
    private const int MaxLength = 500;

    /// <summary>The stored form of a note: its colour and its filtered text. Null when the colour is not one of the editor.</summary>
    public static string? Write(Habbo writer, string colour, string text, IWordFilterManager wordFilter)
    {
        if (colour is not ("9CCEFF" or "FF9CFF" or "9CFF9C" or "FFFF33" or "FFFFFF" or "FF9C9C" or "FFCC66" or "9CFFFF")) {
            return null;
        }

        text = StringCharFilter.Escape(text, allowBreaks: true);
        text = text.Length > MaxLength ? text[..MaxLength] : text;

        return $"{colour} {(writer.Access.Can(PermissionKeys.ChatFilterBypass) ? text : wordFilter.CheckMessage(text))}";
    }
}
