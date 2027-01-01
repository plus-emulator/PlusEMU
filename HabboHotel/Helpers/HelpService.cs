using Microsoft.Extensions.Logging;
using Plus.Core;
using Plus.Core.Settings;
using Plus.HabboHotel.Achievements;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Moderation;
using Plus.HabboHotel.Rooms.Chat.Filter;
using Plus.HabboHotel.Users;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Helpers;

/// <summary>The requests of players for a tour or for help: the queue, the offers to helpers, and the chat between the two players.</summary>
[Singleton]
public interface IHelpService
{
    /// <summary>The request or session the player is part of, or null.</summary>
    PendingHelpTicket? PendingTicket(GameClient session);

    void Ask(GameClient session, int type, string description);

    /// <summary>The player who asked takes the request back.</summary>
    void Cancel(GameClient session);

    void Decide(GameClient session, bool isAccepted);
    void Say(GameClient session, string message);
    void SetTyping(GameClient session, bool isTyping);
    void ShowRequesterRoom(GameClient session);
    void InviteRequester(GameClient session);
    void Resolve(GameClient session);
    void Report(GameClient session, string message);

    /// <summary>Closes the last window of a session. From the player who asked it also rates the helper.</summary>
    void CloseWithFeedback(GameClient session, bool isHelpful);

    /// <summary>Takes back the offer a helper did not answer. Returns false when the helper is in a session.</summary>
    bool Withdraw(GameClient session);

    /// <summary>Offers waiting requests to the helpers who are free now.</summary>
    void OfferWaiting();
}

public sealed class HelpService(IHelperRoster roster, IHelpCaseStore store, ISettingsManager settings, IWordFilterManager wordFilter,
    IModeratorTicketService tickets, IAchievementManager achievements, IUserMaintenanceService currencies, TimeProvider clock,
    ILogger<HelpService> logger) : IHelpService, IStartable, IDisposable
{
    public int StartOrder => 80;

    /// <summary>Keeps database work off the packet threads and the timer.</summary>
    internal Action<Action> Background { get; set; } = work => Task.Run(work);

    public Task Start() => throw new NotImplementedException();
    public void Dispose() { }
    public PendingHelpTicket? PendingTicket(GameClient session) => throw new NotImplementedException();
    public void Ask(GameClient session, int type, string description) => throw new NotImplementedException();
    public void Cancel(GameClient session) => throw new NotImplementedException();
    public void Decide(GameClient session, bool isAccepted) => throw new NotImplementedException();
    public void Say(GameClient session, string message) => throw new NotImplementedException();
    public void SetTyping(GameClient session, bool isTyping) => throw new NotImplementedException();
    public void ShowRequesterRoom(GameClient session) => throw new NotImplementedException();
    public void InviteRequester(GameClient session) => throw new NotImplementedException();
    public void Resolve(GameClient session) => throw new NotImplementedException();
    public void Report(GameClient session, string message) => throw new NotImplementedException();
    public void CloseWithFeedback(GameClient session, bool isHelpful) => throw new NotImplementedException();
    public bool Withdraw(GameClient session) => throw new NotImplementedException();
    public void OfferWaiting() => throw new NotImplementedException();
}
