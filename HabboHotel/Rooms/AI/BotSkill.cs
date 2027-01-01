namespace Plus.HabboHotel.Rooms.AI;

/// <summary>A row in the menu of a bot: the skill, and the text and value the client shows and sends back for it.</summary>
public readonly record struct BotSkill(short Id, string Data = "")
{
    public const short Link = 7;
    public const short Proceed = 8;
    public const short Tour = 10;
    public const short NoPickUp = 12;
}
