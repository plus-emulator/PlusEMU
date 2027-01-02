namespace Plus.HabboHotel.Users;

public sealed record UserObjectSnapshot(int Id, string Username, string Look, string Gender, string Motto,
    int Respect, int DailyRespectPoints, int DailyPetRespectPoints, DateTimeOffset? LastOnlineAt, bool ChangingName,
    int RespectReplenishesLeft = 0, int DailyRespectLimit = 10)
{
    public static UserObjectSnapshot Capture(Habbo habbo) => new(habbo.Id, habbo.Username, habbo.Look,
        habbo.Gender.ToUpperInvariant(), habbo.Motto, habbo.HabboStats?.Respect ?? 0, habbo.HabboStats?.DailyRespectPoints ?? 0,
        habbo.HabboStats?.DailyPetRespectPoints ?? 0, habbo.LastOnlineAt, habbo.ChangingName,
        habbo.HabboStats?.RespectReplenishesLeft ?? 0, habbo.DailyRespectLimit);
}
