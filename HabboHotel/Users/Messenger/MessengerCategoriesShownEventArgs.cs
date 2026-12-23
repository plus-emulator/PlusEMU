namespace Plus.HabboHotel.Users.Messenger;

public sealed class MessengerCategoriesShownEventArgs(IReadOnlyList<MessengerBuddy> moved) : EventArgs
{
    public IReadOnlyList<MessengerBuddy> Moved { get; } = moved;
}
