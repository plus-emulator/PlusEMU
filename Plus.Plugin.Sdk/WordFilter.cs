namespace Plus.Plugin;

/// <summary>The word filter of the hotel.</summary>
public interface IWordFilter
{
    /// <summary>Runs a text through the word filter of the hotel, and also through the word filter of the room when a room is given and loaded.</summary>
    /// <param name="text">At most 4,096 characters. The call throws <see cref="PluginCallException"/> with <see cref="CallError.Invalid"/> for a longer text.</param>
    /// <param name="room">The room whose words are replaced too.</param>
    ValueTask<FilteredText> CheckAsync(string text, RoomId? room = null);
}

/// <param name="Text">The text after the filter.</param>
/// <param name="HasBannedWord">True when the text has a word that the hotel bans players for.</param>
public sealed record FilteredText(string Text, bool HasBannedWord);
