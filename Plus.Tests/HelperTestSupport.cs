using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Plus.Communication.Packets;
using Plus.Communication.Packets.Outgoing;
using Plus.Communication.Packets.Outgoing.Help;
using Plus.Core.Settings;
using Plus.HabboHotel.Achievements;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Helpers;
using Plus.HabboHotel.Moderation;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Rooms.Chat.Filter;
using Plus.HabboHotel.Rooms.Chat.Logs;
using Plus.HabboHotel.Talents;
using Plus.HabboHotel.Users;
using Xunit;

namespace Plus.Tests;

/// <summary>The helper services with a clock, a store in memory and players who record what they receive.</summary>
internal sealed class HelperHotel : IHelpCaseStore, IChatReviewStore
{
    public static readonly DateTimeOffset Start = new(2042, 1, 2, 3, 4, 5, TimeSpan.Zero);

    public HelperHotel()
    {
        var settings = CatalogSnapshotTestSupport.Proxy<ISettingsManager>((method, args) =>
            method == "GetOptionalValue" ? Settings.GetValueOrDefault((string)args[0]!) : throw new NotSupportedException(method));
        var filter = CatalogSnapshotTestSupport.Proxy<IWordFilterManager>((method, args) => method switch
        {
            "CheckMessage" => ((string)args[0]!).Replace("darn", "bobba"),
            "CheckBannedWords" => ((string)args[0]!).Contains("forbidden"),
            _ => throw new NotSupportedException(method)
        });
        var tickets = CatalogSnapshotTestSupport.Proxy<IModeratorTicketService>((method, args) => Record(method, "Forward", () => Tickets.Add((ForwardTicketRequest)args[0]!)));
        var achievements = CatalogSnapshotTestSupport.Proxy<IAchievementManager>((method, args) => method switch
        {
            "get_Achievements" => new Dictionary<string, Achievement>(),
            "ProgressAchievement" => Progress((GameClient)args[0]!, (string)args[1]!, (int)args[2]!),
            _ => throw new NotSupportedException(method)
        });
        var currencies = CatalogSnapshotTestSupport.Proxy<IUserMaintenanceService>((method, args) => method == "GiveCurrency"
            ? Pay((int)args[0]!, (int)args[1]!, (int)args[2]!)
            : throw new NotSupportedException(method));
        var actions = CatalogSnapshotTestSupport.Proxy<IModeratorActionService>((method, args) => Record(method, "Mute", () => Mutes.Add(((int)args[0]!, (long)args[1]!))));
        var roomReports = CatalogSnapshotTestSupport.Proxy<IAdvertisingReportService>((method, args) => Record(method, "Submit", () => RoomReports.Add((int)args[1]!)));
        var users = CatalogSnapshotTestSupport.Proxy<IModeratorUserLookup>((method, args) =>
            method == "GetUsername" ? Players.GetValueOrDefault((int)args[0]!)?.Habbo.Username : throw new NotSupportedException(method));
        var access = CatalogSnapshotTestSupport.Proxy<IAccessControl>((method, args) =>
            method == "Can" ? Players[(int)args[0]!].Habbo.Access.Can((string)args[1]!) : throw new NotSupportedException(method));
        var chatlogs = CatalogSnapshotTestSupport.Proxy<IChatlogManager>((method, _) => Record(method, "FlushAndSave", () => ChatFlushes++));
        var talents = new TalentTrackPresentationTests.FixedTalents([]);

        Help = new(Roster, this, settings, filter, tickets, achievements, currencies, Clock, NullLogger<HelpService>.Instance) { Background = work => work() };
        Reviews = new(Roster, this, chatlogs, settings, roomReports, Clients, users, access, tickets, actions, achievements, Clock,
            NullLogger<ChatReviewService>.Instance)
        { Background = work => work() };
        Duty = new(Roster, Help, Reviews, settings, talents, achievements, Clock, NullLogger<HelperDutyService>.Instance);
        Help.Start();
        Reviews.Start();
        Duty.Start();
    }

    public Dictionary<string, string> Settings { get; } = [];
    public FakeTimeProvider Clock { get; } = new(Start);
    public HelperRoster Roster { get; } = new();
    public SharedTestClients Clients { get; } = new();
    public Dictionary<int, HelperPlayer> Players { get; } = [];
    public HelpService Help { get; }
    public ChatReviewService Reviews { get; }
    public HelperDutyService Duty { get; }

    public List<ClosedHelpCase> Cases { get; } = [];
    public List<ClosedChatReview> ClosedReviews { get; } = [];
    public List<ForwardTicketRequest> Tickets { get; } = [];
    public List<(int UserId, string Group, int Progress)> Achievements { get; } = [];
    public List<(int UserId, int Type, int Amount)> Payments { get; } = [];
    public List<(int UserId, long Seconds)> Mutes { get; } = [];
    public List<int> RoomReports { get; } = [];
    public int ChatFlushes { get; private set; }

    public bool IsRewardEarned { get; set; }
    public ReviewableChat? Chat { get; set; }
    public bool HasInvalidReports { get; set; }
    public double StoredMute { get; set; }

    public HelperPlayer Player(int id, string name, params string[] permissions)
    {
        var player = new HelperPlayer(id, name, permissions);
        Players[id] = player;
        Clients.Online[id] = player.Client;

        return player;
    }

    /// <summary>A helper on duty for everything, with an empty list of messages.</summary>
    public HelperPlayer Helper(int id, string name)
    {
        var helper = Player(id, name, PermissionKeys.HelperTool, PermissionKeys.HelperChatReviews);
        Duty.Update(helper.Client, true, HelperDuties.Tours | HelperDuties.Help | HelperDuties.ChatReviews);
        helper.Sent.Clear();

        return helper;
    }

    public void Pass(int seconds)
    {
        for (var second = 0; second < seconds; second++) {
            Clock.Advance(TimeSpan.FromSeconds(1));
        }
    }

    bool IHelpCaseStore.Save(ClosedHelpCase help, int rewardDailyLimit)
    {
        Cases.Add(help);

        return IsRewardEarned;
    }

    ReviewableChat? IChatReviewStore.ReadChat(int reporterId, int suspectId, uint roomId, DateTimeOffset since, int lines) => Chat;
    void IChatReviewStore.Save(ClosedChatReview review) => ClosedReviews.Add(review);
    bool IChatReviewStore.HasOnlyInvalidReports(int reporterId, int reports, DateTimeOffset since) => HasInvalidReports;
    double IChatReviewStore.ReadMute(int userId) => StoredMute;

    private bool Progress(GameClient client, string group, int progress)
    {
        Achievements.Add((client.GetHabbo().Id, group, progress));

        return true;
    }

    private object Pay(int userId, int type, int amount)
    {
        Payments.Add((userId, type, amount));

        return Task.FromResult(Plus.HabboHotel.Users.Grants.GrantOutcome.Success(amount));
    }

    private static object? Record(string method, string expected, Action record)
    {
        if (method != expected) {
            throw new NotSupportedException(method);
        }

        record();

        return null;
    }
}

internal sealed class HelperPlayer
{
    public HelperPlayer(int id, string name, string[] permissions)
    {
        Habbo = new Habbo
        {
            Id = id,
            Username = name,
            Look = "look-" + name,
            Access = UserAccess.Create([], [.. permissions.Select(permission => new UserPermissionOverride(permission, false))])
        };
        (var client, Sent) = HabbiconTestSupport.Client(Habbo);
        Client = client;
        Habbo.Client = client;
    }

    public Habbo Habbo { get; }
    public GameClient Client { get; }
    public List<(uint Header, byte[] Payload)> Sent { get; }
    public HelpParty Party => new(Habbo.Id, Habbo.Username, Habbo.Look);

    /// <summary>Checks that exactly these messages arrived since the last check.</summary>
    public void Receives(params IServerPacket[] packets)
    {
        var (client, expected) = HabbiconTestSupport.Client(null);

        foreach (var packet in packets) {
            client.Send(packet);
        }

        Assert.Equal(expected.Select(Describe), Sent.Select(Describe));
        Sent.Clear();
    }

    public void Disconnect() => Habbo.Dispose();

    private static string Describe((uint Header, byte[] Payload) message) => $"{message.Header} {Convert.ToHexString(message.Payload)}";
}
