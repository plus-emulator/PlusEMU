namespace Plus.Plugin;

/// <summary>The word filter of the hotel.</summary>
public interface IWordFilter
{
    /// <summary>Runs a text through the word filter of the hotel, and also through the word filter of the room when a room is given and loaded.</summary>
    /// <param name="text">At most 4,096 characters. The call throws <see cref="PluginCallException"/> with <see cref="CallError.Invalid"/> for a longer text.</param>
    /// <param name="room">The room whose words are replaced too.</param>
    ValueTask<FilteredText> CheckAsync(string text, RoomId? room = null);

    /// <summary>
    /// Gives a text as each of these players sees it, only for the players who hide a word of it with their own word filter.
    /// A player who sees the whole text, or who is not online, is not in the answer. It leaves out the word filters of the hotel and the room.
    /// </summary>
    /// <param name="text">At most 4,096 characters. The call throws <see cref="PluginCallException"/> with <see cref="CallError.Invalid"/> for a longer text.</param>
    /// <param name="readers">At most 500 players. The call throws with <see cref="CallError.Invalid"/> for more.</param>
    ValueTask<IReadOnlyDictionary<PlayerId, string>> HideForAsync(string text, IReadOnlyCollection<PlayerId> readers);
}

/// <param name="Text">The text after the filter.</param>
/// <param name="HasBannedWord">True when the text has a word that the hotel bans players for.</param>
public sealed record FilteredText(string Text, bool HasBannedWord);
