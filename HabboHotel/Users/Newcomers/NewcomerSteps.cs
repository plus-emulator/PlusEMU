namespace Plus.HabboHotel.Users.Newcomers;

/// <summary>The screens a new player has not finished yet.</summary>
[Flags]
public enum NewcomerSteps
{
    None = 0,
    Style = 1,
    Room = 2,
}

/// <summary>What the client opens before the hotel, in the login answer.</summary>
public enum LoginAction : short
{
    ChooseStyle = 0,
    ChooseRoom = 1,
}

/// <summary>How much help the client shows a player.</summary>
public enum NoobnessLevel
{
    Old = 0,
    New = 1,
    Beginner = 2,
}
