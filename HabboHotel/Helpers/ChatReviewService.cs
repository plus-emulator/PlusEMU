using Microsoft.Extensions.Logging;
using Plus.Core;
using Plus.Core.Settings;
using Plus.HabboHotel.Achievements;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Moderation;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Rooms.Chat.Logs;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Helpers;

/// <summary>Reports of bullying that guardians judge by the chat of the room, without the names of the players.</summary>
[Singleton]
public interface IChatReviewService
{
    /// <summary>The open report of the player, or null.</summary>
    PendingHelpTicket? PendingTicket(GameClient session);

    void Submit(GameClient reporter, int suspectId, int roomId);
    void Decide(GameClient session, bool isAccepted);
    void Vote(GameClient session, int vote);

    /// <summary>The guardian closes the review. A vote stays.</summary>
    void Leave(GameClient session);

    /// <summary>Takes back the offer a guardian did not answer. Returns false when the guardian is in a review.</summary>
    bool Withdraw(GameClient session);
}

public sealed class ChatReviewService(IHelperRoster roster, IChatReviewStore store, IChatlogManager chatlogs, ISettingsManager settings,
    IAdvertisingReportService roomReports, IGameClientManager clients, IModeratorUserLookup users, IAccessControl access,
    IModeratorTicketService tickets, IModeratorActionService actions, IAchievementManager achievements, TimeProvider clock,
    ILogger<ChatReviewService> logger) : IChatReviewService, IStartable, IDisposable
{
    public int StartOrder => 80;

    /// <summary>Keeps database work off the packet threads and the timer.</summary>
    internal Action<Action> Background { get; set; } = work => Task.Run(work);

    public Task Start() => throw new NotImplementedException();
    public void Dispose() { }
    public PendingHelpTicket? PendingTicket(GameClient session) => throw new NotImplementedException();
    public void Submit(GameClient reporter, int suspectId, int roomId) => throw new NotImplementedException();
    public void Decide(GameClient session, bool isAccepted) => throw new NotImplementedException();
    public void Vote(GameClient session, int vote) => throw new NotImplementedException();
    public void Leave(GameClient session) => throw new NotImplementedException();
    public bool Withdraw(GameClient session) => throw new NotImplementedException();
}
